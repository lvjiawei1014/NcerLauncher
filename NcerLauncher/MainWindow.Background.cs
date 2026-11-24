using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using NcerLauncher.Core;
using NcerLauncher.Services;
using System.Numerics;
using System.Runtime.InteropServices;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    internal static IReadOnlyList<(BackgroundMode Mode, string Label)> BackgroundOptions =>
        [(BackgroundMode.BlurredWallpaper, T("Blurred")), (BackgroundMode.SharpWallpaper, T("OriginalImage")), (BackgroundMode.Translucent, T("Translucent"))];
    internal event Action? BackgroundModeChanged;
    private readonly Brush wallpaperBackground;
    private readonly SolidColorBrush transparentBackground = new(Colors.Transparent);
    private CompositionPropertySet? wallpaperBlend;
    private CompositionEffectFactory? folderBlurFactory;
    private CompositionEffectBrush? folderBlurBrush;
    private CompositionBrush? folderBlurSource;
    private CompositionVisualSurface? folderContentSurface;
    private Visual? folderContentVisual;
    private SpriteVisual? folderBlurVisual;
    private const float FolderBlurAmount = 18;
    private bool BackgroundEffects => ui.AdvancedEffectsEnabled && !accessibility.HighContrast;

    internal void SetBackgroundMode(BackgroundMode mode)
    {
        if (VM.State.BackgroundMode == mode) return;
        bool previouslyHidWallpaper = VM.State.HideWallpaper;
        VM.State.BackgroundMode = mode;
        bool hideWallpaper = VM.State.HideWallpaper;
        bool wallpaperVisibilityChanged = previouslyHidWallpaper != hideWallpaper;
        VM.Save();

        if (wallpaperVisibilityChanged && hideWallpaper)
        {
            ++wallpaperRequest;
            wallpaperLoading = false;
        }
        ApplyBackgroundAppearance(Root.ActualTheme == ElementTheme.Light, !BackgroundEffects, animate: !previouslyHidWallpaper && !hideWallpaper);
        if (wallpaperVisibilityChanged) RefreshFolderBackdrop();
        if (wallpaperVisibilityChanged) RefreshLauncherTransition();
        if (wallpaperVisibilityChanged && !hideWallpaper)
        {
            wallpaperChecked = DateTime.MinValue;
            if (Native.IsWindowVisible(hwnd)) RefreshWallpaper(true);
        }
        BackgroundModeChanged?.Invoke();
    }

    private void ApplyBackgroundAppearance(bool light, bool opaque, bool animate = false)
    {
        bool hideWallpaper = VM.State.HideWallpaper;
        Wallpaper.Visibility = SharpWallpaper.Visibility = hideWallpaper || opaque ? Visibility.Collapsed : Visibility.Visible;
        if (hideWallpaper && !initializing)
            Native.ClearWindowOpacity(hwnd);

        bool useTranslucency = hideWallpaper && !opaque && !initializing;
        useTranslucency = shell.SetPerPixelTransparency(useTranslucency) && useTranslucency;
        if (useTranslucency && SystemBackdrop is null)
        {
            try
            {
                SystemBackdrop = new UnblurredBackdrop();
            }
            catch (Exception ex) when (ex is COMException or NotSupportedException)
            {
                SystemBackdrop = null;
                shell.SetPerPixelTransparency(false);
                TraceInteraction("Window backdrop unavailable: " + ex.Message);
            }
        }
        else if (!useTranslucency && SystemBackdrop is not null)
            SystemBackdrop = null;

        Root.Background = hideWallpaper ? transparentBackground : wallpaperBackground;
        ApplyBackgroundTint(light, opaque);
        UpdateWallpaperMode(animate);
        ApplyWallpaperReveal(transition.Progress);
    }

    internal void SetTranslucentTintOpacity(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        if (VM.State.TranslucentTintOpacity == percent) return;
        VM.State.TranslucentTintOpacity = percent;
        if (SystemBackdrop is UnblurredBackdrop)
            ApplyBackgroundTint(Root.ActualTheme == ElementTheme.Light, opaque: false);
        VM.Save();
    }

    private void ApplyBackgroundTint(bool light, bool opaque)
    {
        Tint.Background = accessibility.HighContrast ? (Brush)Application.Current.Resources["SolidBackgroundFillColorBaseBrush"]
            : new SolidColorBrush(Windows.UI.Color.FromArgb(
                SystemBackdrop is UnblurredBackdrop ? (byte)Math.Round(255 * VM.State.TranslucentTintOpacity / 100.0)
                    : opaque || VM.State.HideWallpaper ? (byte)255 : (byte)(light ? 120 : 105),
                light ? (byte)235 : (byte)8, light ? (byte)240 : (byte)15, light ? (byte)248 : (byte)28));
    }

    private sealed class UnblurredBackdrop : SystemBackdrop
    {
        private Windows.UI.Composition.Compositor? compositor;
        private Windows.UI.Composition.CompositionColorBrush? brush;

        protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
        {
            // ApplyBackgroundAppearance owns the theme tint. This brush needs no default backdrop configuration.
            DispatcherQueue.EnsureSystemDispatcherQueue();
            compositor = new Windows.UI.Composition.Compositor();
            brush = compositor.CreateColorBrush(Colors.Transparent);
            target.SystemBackdrop = brush;
        }

        protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
        {
            target.SystemBackdrop = null;
            brush?.Dispose();
            brush = null;
            compositor?.Dispose();
            compositor = null;
        }
    }
    private void EnsureWallpaperBlend()
    {
        if (wallpaperBlend is not null) return;
        var visual = ElementCompositionPreview.GetElementVisual(Wallpaper);
        wallpaperBlend = visual.Compositor.CreatePropertySet();
        wallpaperBlend.InsertScalar("Mode", VM.State.BlurWallpaper ? 1 : 0);
        wallpaperBlend.InsertScalar("Reveal", 1);
        using var opacity = visual.Compositor.CreateExpressionAnimation("blend.Mode * blend.Reveal");
        opacity.SetReferenceParameter("blend", wallpaperBlend);
        visual.StartAnimation("Opacity", opacity);
    }
    private void UpdateWallpaperMode(bool animate)
    {
        EnsureWallpaperBlend();
        float target = VM.State.BlurWallpaper ? 1 : 0;
        if (animate && BackgroundEffects && ui.AnimationsEnabled)
        {
            using var animation = wallpaperBlend!.Compositor.CreateScalarKeyFrameAnimation();
            animation.InsertExpressionKeyFrame(0, "this.StartingValue");
            animation.InsertKeyFrame(1, target); animation.Duration = TimeSpan.FromMilliseconds(180);
            wallpaperBlend.StartAnimation("Mode", animation);
        }
        else { wallpaperBlend!.StopAnimation("Mode"); wallpaperBlend.InsertScalar("Mode", target); }
    }
    private void ApplyWallpaperReveal(double progress)
    {
        EnsureWallpaperBlend();
        wallpaperBlend!.InsertScalar("Reveal", TransitionEffects && SharpWallpaper.Source is not null ? (float)progress : 1);
    }
    private bool EnsureFolderBackdrop()
    {
        bool preserveTranslucency = SystemBackdrop is UnblurredBackdrop;
        if (folderBlurBrush is not null && preserveTranslucency != (folderContentSurface is not null))
            DisposeFolderBackdrop();
        if (folderBlurBrush is not null) return true;
        if (!BackgroundEffects) return false;
        try
        {
            var compositor = ElementCompositionPreview.GetElementVisual(FolderBackdrop).Compositor;
            using var blur = new GaussianBlurEffect
            {
                Name = "Blur", BlurAmount = 0, BorderMode = EffectBorderMode.Hard,
                Source = new CompositionEffectSourceParameter("Background")
            };
            folderBlurFactory = compositor.CreateEffectFactory(blur, ["Blur.BlurAmount"]);
            folderBlurBrush = folderBlurFactory.CreateBrush();
            if (preserveTranslucency)
            {
                // Sample only launcher controls. The window tint and desktop stay outside the effect.
                folderContentVisual = ElementCompositionPreview.GetElementVisual(LauncherContent);
                folderContentSurface = compositor.CreateVisualSurface();
                folderContentSurface.SourceVisual = folderContentVisual;
                using var size = compositor.CreateExpressionAnimation("content.Size");
                size.SetReferenceParameter("content", folderContentVisual);
                folderContentSurface.StartAnimation(nameof(CompositionVisualSurface.SourceSize), size);
                folderBlurSource = compositor.CreateSurfaceBrush(folderContentSurface);
            }
            else
                folderBlurSource = compositor.CreateBackdropBrush();
            folderBlurBrush.SetSourceParameter("Background", folderBlurSource);
            folderBlurVisual = compositor.CreateSpriteVisual();
            folderBlurVisual.RelativeSizeAdjustment = Vector2.One;
            folderBlurVisual.Brush = folderBlurBrush; folderBlurVisual.Opacity = 0;
            ElementCompositionPreview.SetElementChildVisual(FolderBackdrop, folderBlurVisual);
            return true;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException or NotSupportedException)
        { DisposeFolderBackdrop(); TraceInteraction("Background blur unavailable: " + ex.Message); return false; }
    }
    private void BindFolderBackdrop()
    {
        if (!BackgroundEffects) { SetFolderBackdropProgress(0); return; }
        if (folderMotion is null || !EnsureFolderBackdrop()) return;
        SetFolderBackdropVisible(true);
        using var animation = folderMotion.Compositor.CreateExpressionAnimation("amount * m.Progress");
        animation.SetScalarParameter("amount", FolderBlurAmount);
        animation.SetReferenceParameter("m", folderMotion);
        folderBlurBrush!.StartAnimation("Blur.BlurAmount", animation);
    }
    private void SetFolderBackdropProgress(float progress)
    {
        if (!BackgroundEffects) progress = 0;
        if (progress > 0 && !EnsureFolderBackdrop()) return;
        if (folderBlurBrush is null) return;
        folderBlurBrush.StopAnimation("Blur.BlurAmount");
        folderBlurBrush.Properties.InsertScalar("Blur.BlurAmount", FolderBlurAmount * progress);
        SetFolderBackdropVisible(progress > 0);
    }
    private void SetFolderBackdropVisible(bool visible)
    {
        if (folderContentVisual is not null) folderContentVisual.Opacity = visible ? 0 : 1;
        if (folderBlurVisual is not null) folderBlurVisual.Opacity = visible ? 1 : 0;
    }
    private void RefreshFolderBackdrop()
    {
        if (folderMotion is not null && folderMotionRunning) BindFolderBackdrop();
        else SetFolderBackdropProgress(folderId is not null ? 1 : 0);
    }
    private void DisposeFolderBackdrop()
    {
        SetFolderBackdropVisible(false);
        ElementCompositionPreview.SetElementChildVisual(FolderBackdrop, null);
        folderBlurVisual?.Dispose(); folderBlurBrush?.Dispose(); folderBlurSource?.Dispose(); folderBlurFactory?.Dispose();
        folderContentSurface?.Dispose();
        folderContentSurface = null; folderContentVisual = null;
        folderBlurVisual = null; folderBlurBrush = null; folderBlurSource = null; folderBlurFactory = null;
    }
}
