using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reactive;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using NovaProject.Client.CustomControls.ViewModels;
using NovaProject.Client.Services;
using NovaProject.Core.Infrastructure;
using NovaProject.Core.Infrastructure.Data.Shared;
using NovaProject.Core.Infrastructure.Local;
using NovaProject.Core.Services;

namespace NovaProject.Client.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly NotificationService _notificationService;
    private readonly ChatService _chatService;
    
    [ObservableProperty] private LocalUid _thisUser;
    [ObservableProperty] private bool _isLoggedIn;

    [ObservableProperty] private LoginWindowViewModel _loginWindow;
    public ChatInputViewModel Input { get; set; }
    [ObservableProperty] private ChatBodyViewModel? _body;
    [ObservableProperty] private ChatTitlebarViewModel _titlebar = new();

    [ObservableProperty] private UserListViewModel? _userList;
    
    
    [ObservableProperty] private bool _isPaneOpen;
    [ObservableProperty] private bool _isContextInitialized;
    [ObservableProperty] private bool _wasUserListLoaded;

    [ObservableProperty] private AddConversationOverlayViewModel _addConversationOverlay;

    public MainWindowViewModel(NotificationService notificationService, ChatService chatService)
    {
        _notificationService = notificationService;
        _chatService = chatService;
        Input = new ChatInputViewModel(chatService);
        LoginWindow = new LoginWindowViewModel(chatService);
        AddConversationOverlay = new AddConversationOverlayViewModel();

        if (_chatService.CurrentProfileId != null)
        {
            ThisUser = _chatService.CurrentProfileId;
        }

        _chatService.UserListUpdated += OnUserListUpdated;
        _chatService.AuthenticationSucceeded += OnAuthenticationSucceeded;
        
        SetupConversationList();
    }

    private void OnUserListUpdated(object? sender, List<LocalUid> list)
    {
        WasUserListLoaded = true;
    }
    

    private void OnAuthenticationSucceeded(object? sender, LocalUid user)
    {
        Console.WriteLine("Authentication Succeeded, fetching data....");
        IsLoggedIn = true;
        ThisUser = _chatService.CurrentProfileId!;
        Console.WriteLine("Authentication Succeeded as " + user.ToString());
        SetupConversationList();
    }
    
    [RelayCommand]
    private void TogglePane()
    {
        IsPaneOpen = !IsPaneOpen;
    }

    [RelayCommand]
    private void OpenAddNewConversationOverlay()
    {
        AddConversationOverlay.ToggleVisibilityCommand.Execute(null);
    }

    private void SetupConversationList()
    {
        if (UserList != null)
        {
            UserList.ConversationSwitched -= OpenConversationRequest;
            UserList.Dispose();
        }
        UserList = new UserListViewModel(_chatService, "PersonRegular");
        UserList.ConversationSwitched += OpenConversationRequest;
    }

    private void OpenConversationRequest(LocalUid localUid)
    {
        ChatBodyViewModel chat = _chatService.LoadConversation(localUid);
        Body = chat;
        Titlebar.ChangeConversationContext(localUid);
        Input.ChangeConversationContext(localUid);
        IsContextInitialized = true;
    }

    public void Dispose()
    {
        _chatService.UserListUpdated -= OnUserListUpdated;
        _chatService.AuthenticationSucceeded -= OnAuthenticationSucceeded;

        if (UserList != null)
        {
            UserList.Dispose();
        }
    }
}