using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SpaceGuard.Core.Models;
using SpaceGuard.Core.Utilities;

namespace SpaceGuard.ViewModels.Items;

public sealed partial class ScanItemViewModel : ObservableObject
{
    private readonly CategoryResultViewModel _owner;
    private bool _isChecked;

    public ScanItemViewModel(ScanItem model, CategoryResultViewModel owner, bool isChecked)
    {
        Model = model;
        _owner = owner;
        _isChecked = isChecked && model.IsActionable;
    }

    public ScanItem Model { get; }
    public string Name => Model.Name;
    public string Path => Model.Path;
    public string? Detail => Model.Detail;
    public long Size => Model.Size;
    public bool IsSelectable => Model.IsActionable;
    public bool IsEstimate => Model.IsEstimate;
    public DateTime? Modified => Model.LastModifiedUtc == DateTime.MinValue ? null : Model.LastModifiedUtc.ToLocalTime();
    public string Location => Model.DisplayName is null ? PathUtil.GetDirectory(Model.Path) : (Model.Detail ?? Model.Path);
    public string SizeText => (IsEstimate ? "~" : string.Empty) + ByteSize.Format(Model.Size);

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (!IsSelectable) value = false;
            if (SetProperty(ref _isChecked, value)) _owner.OnItemCheckedChanged(this, value);
        }
    }

    [ObservableProperty]
    private bool _isRemoving;

    internal void SetCheckedSilently(bool value)
    {
        value &= IsSelectable;
        if (_isChecked == value) return;
        _isChecked = value;
        OnPropertyChanged(nameof(IsChecked));
    }

    public bool Matches(string text) =>
        Model.Path.Contains(text, StringComparison.OrdinalIgnoreCase) ||
        (Model.DisplayName?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false);
}

public interface ISelectionHost
{
    void RecalculateSelection();
}

/// <summary>One expandable category card in the results.</summary>
public sealed partial class CategoryResultViewModel : ObservableObject
{
    private readonly ISelectionHost _host;
    private readonly List<ScanItemViewModel> _all;
    private long _selectedBytes;
    private int _selectedCount;
    private bool _bulk;

    public CategoryResultViewModel(CategoryScanResult result, ISelectionHost host, bool preselect, bool isElevated)
    {
        Result = result;
        _host = host;
        NeedsAdmin = result.Category.RequiresAdmin && !isElevated;
        _all = result.Items
            .OrderByDescending(i => i.Size)
            .Select(i => new ScanItemViewModel(i, this, preselect))
            .ToList();
        _visibleItems = new ObservableCollection<ScanItemViewModel>(_all);
        Recount();
    }

    public CategoryScanResult Result { get; }
    public CategoryInfo Info => Result.Category;
    public string Name => Info.Name;
    public string Description => Info.Description;
    public string Icon => Info.Icon;
    public RiskLevel Risk => Info.Risk;
    public bool IsAdvanced => Info.Risk == RiskLevel.Advanced;
    public string? Warning => Info.Warning;
    public string? Note => Result.Note ?? Result.Error;
    public bool HasNote => !string.IsNullOrWhiteSpace(Note);
    public bool NeedsAdmin { get; }
    public int ProtectedSkipped => Result.ProtectedSkipped;
    public bool HasProtectedSkipped => Result.ProtectedSkipped > 0;
    public IReadOnlyList<ScanItemViewModel> AllItems => _all;

    public long TotalBytes => _all.Where(i => i.IsSelectable).Sum(i => i.Size);
    public int ItemCount => _all.Count;
    public int SelectableCount => _all.Count(i => i.IsSelectable);
    public long SelectedBytes => _selectedBytes;
    public int SelectedCount => _selectedCount;
    public bool HasSelection => _selectedCount > 0;
    public string CountText => ItemCount == 1 ? "1 item" : $"{ItemCount:N0} items";
    public bool HasEstimate => _all.Any(i => i.IsEstimate);

    [ObservableProperty]
    private ObservableCollection<ScanItemViewModel> _visibleItems;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private int _matchCount;

    public bool? IsChecked
    {
        get => _selectedCount == 0 ? false : _selectedCount >= SelectableCount ? true : null;
        set => SetAll(value == true);
    }

    public IEnumerable<ScanItemViewModel> SelectedItems => _all.Where(i => i.IsChecked);

    public void SetAll(bool isChecked)
    {
        _bulk = true;
        try
        {
            foreach (var item in _all) item.SetCheckedSilently(isChecked);
        }
        finally
        {
            _bulk = false;
        }
        Recount();
        RaiseSelectionChanged();
    }

    internal void OnItemCheckedChanged(ScanItemViewModel item, bool isChecked)
    {
        _selectedCount += isChecked ? 1 : -1;
        _selectedBytes += isChecked ? item.Size : -item.Size;
        if (!_bulk) RaiseSelectionChanged();
    }

    public void ApplyFilter(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            VisibleItems = new ObservableCollection<ScanItemViewModel>(_all);
            MatchCount = _all.Count;
            return;
        }
        var matches = _all.Where(i => i.Matches(text)).ToList();
        VisibleItems = new ObservableCollection<ScanItemViewModel>(matches);
        MatchCount = matches.Count;
        IsExpanded = matches.Count > 0;
    }

    public void RemoveItems(IReadOnlySet<ScanItemViewModel> removed, string? filter)
    {
        _all.RemoveAll(removed.Contains);
        Recount();
        ApplyFilter(filter);
        OnPropertyChanged(nameof(TotalBytes));
        OnPropertyChanged(nameof(ItemCount));
        OnPropertyChanged(nameof(CountText));
        RaiseSelectionChanged();
    }

    private void Recount()
    {
        _selectedCount = 0;
        _selectedBytes = 0;
        foreach (var i in _all)
        {
            if (!i.IsChecked) continue;
            _selectedCount++;
            _selectedBytes += i.Size;
        }
    }

    private void RaiseSelectionChanged()
    {
        OnPropertyChanged(nameof(IsChecked));
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        _host.RecalculateSelection();
    }

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;
}

/// <summary>A category toggle in the scan setup panel.</summary>
public sealed partial class CategoryOptionViewModel : ObservableObject
{
    private readonly Action<CategoryOptionViewModel> _changed;

    public CategoryOptionViewModel(CategoryInfo info, bool isEnabled, Action<CategoryOptionViewModel> changed)
    {
        Info = info;
        _isEnabled = isEnabled;
        _changed = changed;
    }

    public CategoryInfo Info { get; }
    public string Name => Info.Name;
    public string Description => Info.Description;
    public string Icon => Info.Icon;
    public RiskLevel Risk => Info.Risk;
    public bool RequiresAdmin => Info.RequiresAdmin;
    public string GroupName => Info.Group switch
    {
        CategoryGroup.System => "System",
        CategoryGroup.Browsers => "Browsers",
        CategoryGroup.User => "Your files",
        CategoryGroup.Apps => "App caches",
        CategoryGroup.Privacy => "Privacy",
        _ => "Advanced",
    };

    [ObservableProperty]
    private bool _isEnabled;

    partial void OnIsEnabledChanged(bool value) => _changed(this);
}

public sealed class CleanSummaryViewModel
{
    public CleanSummaryViewModel(CleanResult result)
    {
        Result = result;
        Failures = result.Outcomes.Where(o => o.Status is ItemStatus.Failed or ItemStatus.Skipped).Take(100).ToList();
    }

    public CleanResult Result { get; }
    public long FreedBytes => Result.FreedBytes;
    public int RemovedCount => Result.RemovedCount;
    public int NotRemovedCount => Result.FailedCount + Result.SkippedCount;
    public bool DryRun => Result.DryRun;
    public bool WasCancelled => Result.WasCancelled;
    public string DurationText => Infrastructure.Format.Duration(Result.Duration);
    public IReadOnlyList<ItemOutcome> Failures { get; }
    public bool HasFailures => Failures.Count > 0;

    public string Headline => DryRun
        ? "Simulation complete"
        : WasCancelled ? "Cleaning stopped" : FreedBytes > 0 ? "All clean!" : "Nothing could be removed";

    public string Subtitle => DryRun
        ? $"{Infrastructure.Format.Plural(RemovedCount, "item")} would be removed. Nothing was deleted."
        : $"{Infrastructure.Format.Plural(RemovedCount, "item")} removed in {DurationText}" +
          (NotRemovedCount > 0 ? $" · {NotRemovedCount:N0} skipped (in use or protected)" : string.Empty);
}
