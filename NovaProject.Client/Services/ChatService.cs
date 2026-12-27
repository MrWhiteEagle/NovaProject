using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using Avalonia.Threading;
using NovaProject.Client.CustomControls.ViewModels;
using NovaProject.Core.Infrastructure;
using NovaProject.Core.Infrastructure.DaemonIO;
using NovaProject.Core.Infrastructure.Data.Shared;
using NovaProject.Core.Infrastructure.Data.Shared.DTOs;
using NovaProject.Core.Services;

namespace NovaProject.Client.Services;

public class ChatService
{
    private readonly DaemonBridgeService _bridge;
    private readonly Dictionary<LocalUid, ChatBodyViewModel> _loadedChats = new();
    private ChatBodyViewModel? _currentChat;
    public ObservableCollection<LocalUid> LocalUserList { get; } = new();
    public ObservableCollection<ServerData> ServerList { get; } = new();

    public event EventHandler<List<MessageData>>? ConversationLoaded;
    public event EventHandler<LocalUid>? AuthenticationSucceeded;
    public event EventHandler<string>? AuthenticationFailed;
    public event EventHandler<string>? RegisterFailed;
    public event EventHandler? RegisterSucceeded;
    public event EventHandler<string>? VaultTampered;
    public event EventHandler<List<ServerData>>? ServerListUpdated;
    public event EventHandler<List<LocalUid>>? UserListUpdated;
    
    public bool IsAuthenticated { get; private set; }
    public LocalUid? CurrentProfileId { get; private set; }

    public ChatService(DaemonBridgeService bridge)
    {
        _bridge = bridge;

        _bridge.AuthenticationSuccess += OnBridgeAuthenticationSucceeded;
        _bridge.AuthenticationFailure += OnBridgeAuthenticationFailed;
        _bridge.RegistrationSuccess += OnBridgeRegisterSucceeded;
        _bridge.RegistrationFailure += OnBridgeRegisterFailed;
        _bridge.VaultTamperDetected += OnBridgeVaultTampered;
        _bridge.ConnectionStateChanged += OnBridgeConnectionStateChanged;
        _bridge.MessageReceived += OnBridgeMessageReceived;
        _bridge.ConversationReceived  += OnBridgeConversationLoaded;
        _bridge.UserListReceived += OnBridgeUserListReceived;
        _bridge.ServerListReceived += OnBridgeServerListReceived;
        
        NovaLogger.LogInfo("[CHAT SERVICE] ChatService initialized");
    }

    #region Event Chaining
    private void OnBridgeAuthenticationSucceeded(object? sender, string rawProfile)
    {
        LocalUid currentProfile = LocalUid.Parse(rawProfile);
        CurrentProfileId = currentProfile;
        IsAuthenticated = true;
            
        AuthenticationSucceeded?.Invoke(this, currentProfile);
    }

    private void OnBridgeAuthenticationFailed(object? sender, string reason)
    {
        IsAuthenticated = false;
        AuthenticationFailed?.Invoke(this, reason);
    }

    private void OnBridgeRegisterFailed(object? sender, string reason)
    {
        RegisterFailed?.Invoke(this, reason);
    }

    private void OnBridgeRegisterSucceeded(object? sender, EventArgs e)
    {
        RegisterSucceeded?.Invoke(this, EventArgs.Empty);
    }

    private void OnBridgeVaultTampered(object? sender, string details)
    {
        VaultTampered?.Invoke(this, details);
    }

    private void OnBridgeConnectionStateChanged(object? sender, bool isConnected)
    {
        if (!isConnected)
            IsAuthenticated = false;
    }

    private void OnBridgeMessageReceived(object? sender, MessageData message)
    {
        var conversationContext = LocalUid.Parse(message.ConversationId);
        if (_loadedChats.TryGetValue(conversationContext, out var chat))
            chat.Messages.Add(message);
        else
            NovaLogger.LogError($"[CHAT SERVICE] Received message for nonexistent {conversationContext}.");
    }

    private void OnBridgeConversationLoaded(object? sender, ConversationHistoryDto historyDto)
    {
        var uid = LocalUid.Parse(historyDto.ConversationContext);
        if (_loadedChats.TryGetValue(uid, out var chat))
            chat.UpdateChatHistory(historyDto.Messages);
        else
            NovaLogger.LogError($"[CHAT SERVICE] Received chat history for an unrequested and unloaded conversation with id {uid}");
    }

    private void OnBridgeUserListReceived(object? sender, List<LocalUid> userList)
    {
        LocalUserList.Clear();
        foreach (var user in userList)
            LocalUserList.Add(user);
        UserListUpdated?.Invoke(this, userList);
    }

    private void OnBridgeServerListReceived(object? sender, List<ServerData> serverList)
    {
        ServerList.Clear();
        foreach (var server in serverList)
            ServerList.Add(server);
        ServerListUpdated?.Invoke(this, serverList);
    }
    #endregion
    
    #region UI Commands
    public void Login(string username, string password) => _bridge.Login(username, password);
    public void Logout() => _bridge.Logout();
    public void Register(string username, string password) => _bridge.Register(username, password);
    public void LockVault() => _bridge.LockVault();
    
    public void ConnectToServer(ServerData data) => _bridge.ConnectToServer(data);
    public void DisconnectFromServer() => _bridge.DisconnectFromServer();
    
    public void RefreshServerList() => _bridge.RequestServerList();
    public void RefreshLocalUsers() => _bridge.RequestKnownUserList();
    public void RequestFullServerList() => _bridge.RequestFullServerUserList();
    public ChatBodyViewModel LoadConversation(LocalUid localUid)
    {
        if (_loadedChats.TryGetValue(localUid, out var chat))
            return chat;
        _bridge.LoadConversation(localUid);
        var newChat = new ChatBodyViewModel(localUid, this);
        _loadedChats.Add(localUid, newChat);
        return newChat;
    }
    
    public void SendMessage(MessageData msg)
    {
        if (!IsAuthenticated || CurrentProfileId == null)
        {
            NovaLogger.LogError($"[CHAT SERVICE] User {CurrentProfileId} is not authenticated, cannot send message.");
            return;
        }
        
        OnBridgeMessageReceived(this, msg);
        _bridge.SendMessage(msg);
    }
    public void SendPrivateConversationRequest(string serverHandle) => _bridge.SendPrivateConversationRequest(serverHandle);
    
    #endregion
    
    private void RegisterChat(ChatBodyViewModel chatBody, LocalUid userId)
    {
        _loadedChats.Add(userId, chatBody);
    }
}