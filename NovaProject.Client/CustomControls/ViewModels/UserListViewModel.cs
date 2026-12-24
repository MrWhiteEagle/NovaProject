using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Avalonia.Logging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using NovaProject.Client.Services;
using NovaProject.Client.ViewModels;
using NovaProject.Core.Infrastructure;
using NovaProject.Core.Infrastructure.Data.Shared;
using NovaProject.Core.Services;

namespace NovaProject.Client.CustomControls.ViewModels;

public partial class UserListViewModel : ViewModelBase
{
    private readonly ChatService _chatService;
    public string TabIconName { get; set; }
    public ObservableCollection<UserListDisplayItem> DisplayItemList { get; } = [];

    public event Action<LocalUid>? ConversationSwitched;
    

    public UserListViewModel(ChatService chatService, string tabIconName)
    {
        _chatService = chatService;
        TabIconName = tabIconName;
        Initialize();
    }

    private void Initialize()
    {
        _chatService.UserListUpdated += OnUserListUpdated;
        _chatService.RefreshLocalUsers();
    }
    
    private void OnUserListUpdated(object? sender, List<LocalUid>? data)
    {
        if (data == null) return;
        DisplayItemList.Clear();
        foreach (var item in data)
        {
            DisplayItemList.Add(item.ToDisplayItem());
        }
    }

    [RelayCommand]
    public void LoadAndSwitchConversation(LocalUid luid)
    {
        ConversationSwitched?.Invoke(luid);
    }

    public void Dispose()
    {
        _chatService.UserListUpdated -= OnUserListUpdated;
    }
}