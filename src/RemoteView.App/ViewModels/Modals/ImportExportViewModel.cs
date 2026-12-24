using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Services;
using RemoteView.App.ViewModels.Modals.List;
using RemoteView.Core.Import;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>
/// Settings → "가져오기/내보내기" (CM-09, CM-10): mRemoteNG and .rdp import (the file dialog first, then the import modal
/// over the settings) and the way to the .rdp export (the connection list's ⋯ menu). Import is off in a read-only
/// session.
/// </summary>
public sealed partial class ImportExportViewModel : ObservableObject
{
    private readonly ICatalogService _catalog;
    private readonly IDialogService _dialogs;
    private readonly IFileDialogService _files;

    public ImportExportViewModel(ICatalogService catalog, IDialogService dialogs, IFileDialogService files)
    {
        _catalog = catalog;
        _dialogs = dialogs;
        _files = files;
        _catalog.ReadOnlyChanged += OnReadOnlyChanged;
    }

    /// <summary>The connection file could not be read: nothing can be imported in this session.</summary>
    public bool IsReadOnly => _catalog.IsReadOnly;

    /// <summary>Stops following the catalog (the settings modal closed).</summary>
    public void Detach() => _catalog.ReadOnlyChanged -= OnReadOnlyChanged;

    [RelayCommand(CanExecute = nameof(CanImport))]
    private Task ImportMremoteNgAsync() => ImportAsync(ImportSource.MremoteNg);

    [RelayCommand(CanExecute = nameof(CanImport))]
    private Task ImportRdpAsync() => ImportAsync(ImportSource.RdpFile);

    /// <summary>The connection list over the settings (the export starts from its selection).</summary>
    [RelayCommand]
    private Task OpenConnectionListAsync() => _dialogs.ShowModalAsync<ConnectionListViewModel>();

    private bool CanImport() => !_catalog.IsReadOnly;

    private async Task ImportAsync(ImportSource source)
    {
        var paths = ImportViewModel.PickSources(_files, source);
        if (paths.Count == 0)
        {
            return;
        }

        await _dialogs.ShowModalAsync<ImportViewModel>(vm => vm.Start(source, paths));
    }

    private void OnReadOnlyChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsReadOnly));
        ImportMremoteNgCommand.NotifyCanExecuteChanged();
        ImportRdpCommand.NotifyCanExecuteChanged();
    }
}
