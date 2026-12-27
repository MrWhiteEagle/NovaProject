using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace NovaProject.Client.CustomControls;

public partial class AddConversationOverlay : UserControl
{
    public AddConversationOverlay()
    {
        InitializeComponent();
    }

    private void CloseButton_OnClick(object? sender, RoutedEventArgs e)
    {
        this.IsVisible = false;
    }
}