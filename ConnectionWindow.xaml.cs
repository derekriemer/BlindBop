using System.Windows;
using BlindBop.Models;

namespace BlindBop;

public partial class ConnectionWindow : Window
{
    public ConnectionWindow(ConnectionSettings settings)
    {
        InitializeComponent();
        HostTextBox.Text = settings.Host;
        PortTextBox.Text = settings.Port.ToString();
        PasswordBox.Password = settings.Password;
        RememberCheckBox.IsChecked = settings.Remember;
        HostTextBox.Focus();
        HostTextBox.SelectAll();
    }

    public ConnectionSettings Settings { get; private set; } = new();

    private void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        var hostText = HostTextBox.Text.Trim();
        if (Uri.TryCreate(hostText, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            hostText = uri.Host;
            if (uri.Port > 0 && PortTextBox.Text.Trim() == "6600")
            {
                PortTextBox.Text = uri.Port.ToString();
            }
        }

        if (string.IsNullOrWhiteSpace(hostText))
        {
            ErrorTextBlock.Text = "Host is required.";
            HostTextBox.Focus();
            return;
        }

        if (!int.TryParse(PortTextBox.Text, out var port) || port is < 1 or > 65535)
        {
            ErrorTextBlock.Text = "Port must be between 1 and 65535.";
            PortTextBox.Focus();
            PortTextBox.SelectAll();
            return;
        }

        Settings = new ConnectionSettings
        {
            Host = hostText,
            Port = port,
            Password = PasswordBox.Password,
            Remember = RememberCheckBox.IsChecked == true
        };

        DialogResult = true;
    }
}
