using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using NovaProject.Core.Infrastructure.Data.Shared;

namespace NovaProject.Client.ViewModels;

public partial class ServerLoginWindowViewModel : ViewModelBase
{
    [ObservableProperty] private LocalUid _currentUserContext;
    [ObservableProperty] private List<ServerData> _savedServers;
}