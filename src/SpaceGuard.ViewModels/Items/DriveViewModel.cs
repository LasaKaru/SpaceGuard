using CommunityToolkit.Mvvm.ComponentModel;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.ViewModels.Items;

public sealed partial class DriveViewModel : ObservableObject
{
    public DriveViewModel(DriveModel model, bool isSelected = false)
    {
        _model = model;
        _isSelected = isSelected;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Label), nameof(TotalBytes), nameof(FreeBytes), nameof(UsedBytes), nameof(UsedPercent),
        nameof(FreeText), nameof(UsageText), nameof(IsLow), nameof(IsCritical), nameof(Title), nameof(TypeText))]
    private DriveModel _model;

    [ObservableProperty]
    private bool _isSelected;

    public string RootPath => Model.RootPath;
    public string Name => Model.Name;
    public string Label => Model.Label;
    public string Title => $"{Model.Label} ({Model.Name})";
    public string TypeText => Model.TypeText;
    public bool IsSystemDrive => Model.IsSystemDrive;
    public bool IsRemovable => Model.DriveType == DriveType.Removable;
    public long TotalBytes => Model.TotalBytes;
    public long FreeBytes => Model.FreeBytes;
    public long UsedBytes => Model.UsedBytes;
    public double UsedPercent => Math.Round(Model.UsedPercent, 1);
    public string FreeText => $"{ByteSize.Format(Model.FreeBytes)} free";
    public string UsageText => $"{ByteSize.Format(Model.UsedBytes)} of {ByteSize.Format(Model.TotalBytes)} used";
    public bool IsLow => Model.FreePercent < 15;
    public bool IsCritical => Model.FreePercent < 7;
}
