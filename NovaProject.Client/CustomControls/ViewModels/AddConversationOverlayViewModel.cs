using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NovaProject.Client.ViewModels;
using NovaProject.Core.Infrastructure.Data.Shared;

namespace NovaProject.Client.CustomControls.ViewModels;

public partial class AddConversationOverlayViewModel : ViewModelBase
{
    [ObservableProperty] private ServerData _serverDataContext;
    [ObservableProperty] private string _searchText;
    [ObservableProperty] private bool _isOverlayVisible = false;

    [RelayCommand]
    private void ToggleVisibility()
    {
        IsOverlayVisible = !IsOverlayVisible;
    }

}