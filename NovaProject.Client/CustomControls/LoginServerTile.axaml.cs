using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using NovaProject.Core.Infrastructure.Data.Shared;

namespace NovaProject.Client.CustomControls;

public partial class LoginServerTile : UserControl
{
    public LoginServerTile()
    {
        InitializeComponent();
    }

    public static readonly StyledProperty<ServerData> ServerContextProperty =
        AvaloniaProperty.Register<LoginServerTile, ServerData>(nameof(ServerContext));

    public ServerData ServerContext
    {
        get => GetValue(ServerContextProperty);
        set => SetValue(ServerContextProperty, value);
    }
}