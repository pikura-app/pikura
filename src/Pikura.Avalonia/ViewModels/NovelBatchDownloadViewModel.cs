using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Pikura.Avalonia.Localization;
using Pikura.Avalonia.Services;
using Pikura.Core.Models;
using Pikura.Core.Services;
using Pikura.Core.Settings;

namespace Pikura.Avalonia.ViewModels;

public sealed record NovelDownloadItem(string Id, string Title, string? UserName, string? UserId, string? CoverUrl);

/// <summary>Format and translation choices for downloading several novels at once. Each novel is saved as its own file.</summary>
public partial class NovelBatchDownloadViewModel : ObservableObject
{
    [ObservableProperty] private bool _exportTxt;
    [ObservableProperty] private bool _exportEpub = true;
    [ObservableProperty] private bool _exportPdf;
    [ObservableProperty] private bool _exportDocx;
    [ObservableProperty] private bool _exportTranslated;

    private static string Translator => AppServices.Get<SettingsService>().Current.NovelTranslator == "hoshi" ? "hoshi" : "google";

    public string ExportTranslatedLabel =>
        LocalizationService.F("Novel_ExportTranslated", Translator == "hoshi" ? "Hoshi" : "Google Translate");

    /// <summary>The translator can change in a novel tab; call before showing the options.</summary>
    public void RefreshTranslator() => OnPropertyChanged(nameof(ExportTranslatedLabel));

    /// <summary>Adds one job per format, with one target (one file) per novel. Returns the number of novels queued.</summary>
    public async Task<int> QueueAsync(IReadOnlyList<NovelDownloadItem> novels)
    {
        if (novels.Count == 0) return 0;
        var coordinator = AppServices.Get<DownloadCoordinator>();
        coordinator.NovelTranslator ??= NovelTranslation.TranslateChapterAsync;
        var formats = new List<NovelExportFormat>();
        if (ExportTxt) formats.Add(NovelExportFormat.Txt);
        if (ExportEpub) formats.Add(NovelExportFormat.Epub);
        if (ExportPdf) formats.Add(NovelExportFormat.Pdf);
        if (ExportDocx) formats.Add(NovelExportFormat.Docx);
        if (formats.Count == 0) formats.Add(NovelExportFormat.Epub);
        var translator = ExportTranslated ? Translator : null;
        var language = ExportTranslated ? LocalizationService.Instance.Culture.TwoLetterISOLanguageName : null;
        var name = novels.Count == 1 ? novels[0].Title : LocalizationService.F("Novel_BatchJobName", novels.Count);
        foreach (var format in formats)
        {
            var targets = novels.Select(n => new DownloadTarget
            {
                TargetId = DownloadCoordinator.NovelTargetId(format, [n.Id], translator, language),
                Name = n.Title,
                UserName = n.UserName,
                UserId = n.UserId,
                ThumbnailUrl = n.CoverUrl,
                Type = TargetType.Novel,
            }).ToList();
            await coordinator.CreateJobAsync(DownloadJobType.ImageId,
                $"{name} ({format.ToString().ToUpperInvariant()}{(language is null ? "" : ", " + language)})", targets,
                new SettingsOverride { UseGlobalSettings = true }, startImmediately: true);
        }
        return novels.Count;
    }
}
