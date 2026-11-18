using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;

namespace NcerLauncher;

public sealed partial class MainWindow
{
    private CompositionPropertySet? wallpaperBlend;
    private CompositionEffectFactory? folderBlurFactory;
    private CompositionEffectBrush? folderBlurBrush;
    private CompositionBackdropBrush? folderBlurSource;
    private SpriteVisual? folderBlurVisual;
    private const float FolderBlurAmount = 18;
    private bool BackgroundEffects => ui.AdvancedEffectsEnabled && !accessibility.HighContrast;

    internal void SetBlurWallpaper(bool blur)
    {
        if (VM.State.BlurWallpaper == blur) return;
        VM.State.BlurWallpaper = blur; VM.Save();
        UpdateWallpaperMode(true);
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
        folderBlurVisual!.Opacity = 1;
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
        folderBlurVisual!.Opacity = progress > 0 ? 1 : 0;
    }
    private void RefreshBackgroundEffects()
    {
        UpdateWallpaperMode(false);
        ApplyWallpaperReveal(transition.Progress);
        if (folderMotion is not null && folderMotionRunning) BindFolderBackdrop();
        else SetFolderBackdropProgress(folderId is not null ? 1 : 0);
    }
    private void DisposeFolderBackdrop()
    {
        ElementCompositionPreview.SetElementChildVisual(FolderBackdrop, null);
        folderBlurVisual?.Dispose(); folderBlurBrush?.Dispose(); folderBlurSource?.Dispose(); folderBlurFactory?.Dispose();
        folderBlurVisual = null; folderBlurBrush = null; folderBlurSource = null; folderBlurFactory = null;
    }
}
