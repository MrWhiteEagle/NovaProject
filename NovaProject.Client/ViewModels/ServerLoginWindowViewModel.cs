using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NovaProject.Client.Services;
using NovaProject.Core.Infrastructure.Data.Shared;

namespace NovaProject.Client.ViewModels;

public partial class ServerLoginWindowViewModel : ViewModelBase
{
    private ChatService _chatService;
    [ObservableProperty] private LocalUid _currentUserContext;
    [ObservableProperty] private List<ServerData> _savedServers;

    public ServerLoginWindowViewModel(ChatService chatService)
    {
        this._chatService = chatService;
        this._chatService.ServerListUpdated += OnServerListRefreshed;
    }

    [RelayCommand]
    private void OnServerLogin(ServerData serverData)
    {
        
    }

    [RelayCommand]
    private void RefreshServerList()
    {
        _chatService.RefreshServerList();
    }

    private void OnServerListRefreshed(object? sender, List<ServerData> servers)
    {
        SavedServers.Clear();
        SavedServers.AddRange(servers);
    }
    
    
}