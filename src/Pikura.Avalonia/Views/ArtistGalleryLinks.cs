using Avalonia.Controls;
using Pikura.Avalonia.Services;
using Pikura.Avalonia.ViewModels;

namespace Pikura.Avalonia.Views;

/// <summary>Shared "Open artist gallery in new tab" action for every screen.</summary>
public static class ArtistGalleryLinks
{
    public static async void OpenInNewTab(Control from, string? userId)
    {
        if (string.IsNullOrWhiteSpace(userId)) return;
        try
        {
            (TopLevel.GetTopLevel(from) as MainWindow)?.LoadGalleryView();
            await AppServices.Get<GalleryViewModel>().OpenArtistInNewTabAsync(userId);
        }
        catch { }
    }
}
