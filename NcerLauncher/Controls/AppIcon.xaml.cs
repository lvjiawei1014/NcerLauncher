using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
namespace NcerLauncher.Controls;
public sealed partial class AppIcon : UserControl
{
    public AppIcon(double size)
    {
        InitializeComponent(); Width = Height = size;
        Plate.CornerRadius = new CornerRadius(size * .22);
        Artwork.Width = Artwork.Height = size * .76;
        Placeholder.FontSize = size * .48;
        IsHitTestVisible = false;
    }
    public void SetImage(string path) { Picture.Source = new BitmapImage(new Uri(path)); Placeholder.Visibility = Visibility.Collapsed; }
    public void SetContent(UIElement content) { Artwork.Children.Clear(); Artwork.Children.Add(content); }
    public void SetFolderGlyph() { Placeholder.Glyph = "\uE8B7"; }
}
