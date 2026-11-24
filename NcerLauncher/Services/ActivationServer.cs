using System.IO.Pipes;
using System.Security.Principal;
using NcerLauncher.Core;

namespace NcerLauncher.Services;

internal sealed class ActivationServer : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    internal static string PipeName =>
#if MSIX
        "NcerLauncher.Msix.Activation.1." + AppIdentity.Hash(
            Windows.ApplicationModel.Package.Current.Id.FamilyName + "|" +
            System.Diagnostics.Process.GetCurrentProcess().SessionId + "|" +
            WindowsIdentity.GetCurrent().User!.Value + (MainWindow.InteractionDataDirectory ?? ""));
#else
        "NcerLauncher.Activation.1." + AppIdentity.Hash(WindowsIdentity.GetCurrent().User!.Value + (MainWindow.InteractionDataDirectory ?? ""));
#endif
    public ActivationServer(Action<ActivationRequest, uint?> receive) => _ = RunAsync(receive);
    private async Task RunAsync(Action<ActivationRequest, uint?> receive)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop.Token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(1));
                byte[] data = new byte[1];
                if (await pipe.ReadAsync(data, timeout.Token) != 1 || !ActivationRequests.IsValid(data[0])) continue;
                var request = (ActivationRequest)data[0];
                uint? pressed = null;
                if (request == ActivationRequest.ToggleTaskbar)
                {
                    byte[] timestamp = new byte[8];
                    await pipe.ReadExactlyAsync(timestamp, timeout.Token);
                    ulong encoded = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(timestamp);
                    if (encoded != 0 && encoded <= (ulong)uint.MaxValue + 1) pressed = (uint)(encoded - 1);
                }
                receive(request, pressed);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { if (!stop.IsCancellationRequested) await Task.Delay(100); }
        }
    }
    internal static async Task<bool> SendAsync(ActivationRequest request)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await pipe.ConnectAsync(timeout.Token);
            await pipe.WriteAsync(new[] { (byte)request }, timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException) { return false; }
    }
    public void Dispose() => stop.Cancel();
}
