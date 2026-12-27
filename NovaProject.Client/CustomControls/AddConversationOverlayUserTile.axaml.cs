using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using NovaProject.Core.Infrastructure.Data.Shared;

namespace NovaProject.Client.CustomControls;

public partial class AddConversationOverlayUserTile : UserControl
{
    public AddConversationOverlayUserTile()
    {
        InitializeComponent();
    }

    public static readonly StyledProperty<LocalUid> ServerUserUidProperty =
        AvaloniaProperty.Register<AddConversationOverlayUserTile, LocalUid>(nameof(ServerUserUid));

    public LocalUid ServerUserUid
    {
        get => GetValue(ServerUserUidProperty);
        set => SetValue(ServerUserUidProperty, value);
    }
}