using Avalonia.Controls;
using Avalonia.VisualTree;
using Pikura.Avalonia.Services;
using Pikura.Avalonia.ViewModels;

namespace Pikura.Avalonia.Views;

/// <summary>Shared "Open artist gallery in new tab" action for every screen.</summary>
public static class ArtistGalleryLinks
{
    public static async void OpenInNewTab(Control from, string? userId, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        try
        {
            // Inside Gallery the tab opens in the background; from other screens we go to Gallery and show it.
            var inGallery = from.FindAncestorOfType<Gallery.GalleryView>(includeSelf: true) != null;
            if (!inGallery) (TopLevel.GetTopLevel(from) as MainWindow)?.LoadGalleryView();
            await AppServices.Get<GalleryViewModel>().OpenArtistInNewTabAsync(userId, activate: !inGallery, name, allowDuplicate: true);
        }
        catch { }
    }
}
