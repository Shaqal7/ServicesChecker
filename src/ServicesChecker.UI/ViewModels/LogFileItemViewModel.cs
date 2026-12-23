using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ServicesChecker.Domain.Entities;
using ServicesChecker.Domain.Enums;
using ServicesChecker.Infrastructure.Configuration;
using ServicesChecker.UI.Resources;

namespace ServicesChecker.UI.ViewModels;

public partial class LogFileItemViewModel : ObservableObject
{
    [ObservableProperty]
    private string _filePath = string.Empty;

    [ObservableProperty]
    private string _fileName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileSizeFormatted))]
    private long _fileSizeBytes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusColor))]
    private bool _exists;

    [ObservableProperty]
    private DateTime? _lastModified;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFromProfile))]
    [NotifyPropertyChangedFor(nameof(OriginText))]
    private ItemOrigin _origin = ItemOrigin.Local;

    /// <summary>True for an item defined only by the team profile (read-only).</summary>
    public bool IsFromProfile => Origin == ItemOrigin.Profile;

    public string OriginText => OriginTexts.For(Origin);

    public string FileSizeFormatted
    {
        get
        {
            if (FileSizeBytes <= 0) return "0 B";

            string[] sizes = ["B", "KB", "MB", "GB", "TB"];
            int order = 0;
            double size = FileSizeBytes;

            while (size >= 1024 && order < sizes.Length - 1)
            {
                order++;
                size /= 1024;
            }

            return $"{size.ToString("0.##", CultureInfo.InvariantCulture)} {sizes[order]}";
        }
    }

    public string StatusColor => Exists ? "#10B981" : "#EF4444";

    public static LogFileItemViewModel FromEntity(LogFileInfo entity, ItemOrigin origin = ItemOrigin.Local)
    {
        return new LogFileItemViewModel
        {
            FilePath = entity.FilePath,
            FileName = DisplayText.LogFileName(entity.FileName, entity.FilePath),
            FileSizeBytes = entity.FileSizeBytes,
            Exists = entity.Exists,
            LastModified = entity.LastModified,
            Origin = origin
        };
    }

    public LogFileInfo ToEntity()
    {
        return new LogFileInfo
        {
            FilePath = FilePath,
            FileName = FileName,
            FileSizeBytes = FileSizeBytes,
            Exists = Exists,
            LastModified = LastModified
        };
    }
}
