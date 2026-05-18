using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ChatGroupClient;

public partial class MainWindow : Window
{
    private TcpClient? _client;
    private NetworkStream? _stream;
    private CancellationTokenSource? _cts;

    private string _clientId = "";

    private readonly Dictionary<string, string> _clientNames = new();

    public MainWindow()
    {
        InitializeComponent();
    }

    private string GetOrCreateClientId()
    {
        string filePath = "client_id.txt";

        if (File.Exists(filePath))
        {
            return File.ReadAllText(filePath).Trim();
        }

        string clientId = Guid.NewGuid().ToString();

        File.WriteAllText(filePath, clientId);

        return clientId;
    }

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        if (_client?.Connected == true)
        {
            Disconnect();
            return;
        }

        string ip = IpTextBox.Text.Trim();
        string username = UsernameTextBox.Text.Trim();

        if (!int.TryParse(PortTextBox.Text.Trim(), out int port))
        {
            MessageBox.Show("Port không hợp lệ");
            return;
        }

        if (string.IsNullOrWhiteSpace(username))
        {
            MessageBox.Show("Username không được để trống");
            return;
        }

        try
        {
            _clientId = GetOrCreateClientId();

            _clientNames[_clientId] = username;

            _client = new TcpClient();
            await _client.ConnectAsync(ip, port);
            _stream = _client.GetStream();
            _cts = new CancellationTokenSource();

            await SendRawAsync($"{_clientId}|{username}");

            SetConnectedState(true);
            AppendChatBlock("[SYSTEM] Kết nối server thành công.", false, "SYSTEM", "");

            _ = ReceiveLoopAsync(_cts.Token);
        }
        catch (Exception ex)
        {
            AppendChatBlock($"[ERROR] Không thể kết nối server: {ex.Message}", false, "SYSTEM", "");
            Disconnect();
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested && _client?.Connected == true)
            {
                string data = await ReadMessageAsync(token);

                string[] parts = data.Split('|', 5);

                string senderClientId = "SYSTEM";
                string messageType = "TEXT";

                if (parts.Length >= 2)
                {
                    senderClientId = parts[0].Trim();
                    messageType = parts[1].Trim().ToUpper();
                }

                if (messageType == "USERLIST")
                {
                    string userListText = parts.Length >= 3 ? parts[2] : "";

                    Dispatcher.Invoke(() =>
                    {
                        UpdateOnlineUsers(userListText);
                    });

                    continue;
                }

                bool isMine = senderClientId == _clientId;

                Dispatcher.Invoke(() =>
                {
                    string username = GetDisplayName(senderClientId, isMine);
                    string time = DateTime.Now.ToString("HH:mm:ss");
                    string content = data;

                    if (parts.Length == 5)
                    {
                        string part2 = parts[2].Trim();
                        string part3 = parts[3].Trim();
                        string part4 = parts[4].Trim();

                        if (IsTimeText(part2))
                        {
                            // Format:
                            // clientId|TEXT|14:03:21|Client1|message
                            // clientId|STICKER|14:03:21|Client1|clap.png
                            time = part2;
                            username = part3;
                            content = part4;
                        }
                        else
                        {
                            // Format chuẩn:
                            // clientId|TEXT|Client1|14:03:21|message
                            // clientId|STICKER|Client1|14:03:21|clap.png
                            username = part2;
                            time = part3;
                            content = part4;
                        }

                        if (!string.IsNullOrWhiteSpace(senderClientId) &&
                            senderClientId != "SYSTEM" &&
                            !string.IsNullOrWhiteSpace(username))
                        {
                            _clientNames[senderClientId] = username;
                        }
                    }
                    else if (parts.Length == 3)
                    {
                        string rawMessage = parts[2];

                        if (messageType == "STICKER")
                        {
                            // Format cũ:
                            // clientId|STICKER|clap.png
                            content = rawMessage.Trim();
                            username = GetDisplayName(senderClientId, isMine);
                            time = DateTime.Now.ToString("HH:mm:ss");
                        }
                        else
                        {
                            string[] messageParts = rawMessage.Split('|', 3);

                            if (messageParts.Length == 3)
                            {
                                // Format cũ:
                                // clientId|TEXT|14:03:21 | Client1 | message
                                time = messageParts[0].Trim();
                                username = messageParts[1].Trim();
                                content = messageParts[2].Trim();

                                if (!string.IsNullOrWhiteSpace(senderClientId) &&
                                    senderClientId != "SYSTEM" &&
                                    !string.IsNullOrWhiteSpace(username))
                                {
                                    _clientNames[senderClientId] = username;
                                }
                            }
                            else
                            {
                                // Format cũ:
                                // clientId|TEXT|[14:03:21] Client1: message
                                ParseOldMessage(rawMessage, isMine, senderClientId, out username, out time, out content);

                                if (!string.IsNullOrWhiteSpace(senderClientId) &&
                                    senderClientId != "SYSTEM" &&
                                    !string.IsNullOrWhiteSpace(username))
                                {
                                    _clientNames[senderClientId] = username;
                                }
                            }
                        }
                    }

                    if (messageType == "STICKER")
                    {
                        AppendStickerBlock(content, isMine, username, time);
                    }
                    else
                    {
                        AppendChatBlock(content, isMine, username, time);
                    }
                });
            }
        }
        catch
        {
            Dispatcher.Invoke(() =>
            {
                AppendChatBlock("[SYSTEM] Đã mất kết nối server.", false, "SYSTEM", "");
                Disconnect();
            });
        }
    }

    private string GetDisplayName(string senderClientId, bool isMine)
    {
        if (senderClientId == "SYSTEM")
        {
            return "SYSTEM";
        }

        if (isMine)
        {
            return UsernameTextBox.Text.Trim();
        }

        if (_clientNames.TryGetValue(senderClientId, out string? username) &&
            !string.IsNullOrWhiteSpace(username))
        {
            return username;
        }

        return senderClientId;
    }

    private bool IsTimeText(string text)
    {
        return TimeSpan.TryParse(text, out _);
    }

    private void ParseOldMessage(
        string rawMessage,
        bool isMine,
        string senderClientId,
        out string username,
        out string time,
        out string content)
    {
        username = GetDisplayName(senderClientId, isMine);
        time = DateTime.Now.ToString("HH:mm:ss");
        content = rawMessage;

        if (rawMessage.StartsWith("[") && rawMessage.Contains("]") && rawMessage.Contains(":"))
        {
            int closeBracketIndex = rawMessage.IndexOf(']');
            int colonIndex = rawMessage.IndexOf(':', closeBracketIndex);

            if (closeBracketIndex > 0 && colonIndex > closeBracketIndex)
            {
                time = rawMessage.Substring(1, closeBracketIndex - 1).Trim();

                username = rawMessage
                    .Substring(closeBracketIndex + 1, colonIndex - closeBracketIndex - 1)
                    .Trim();

                content = rawMessage
                    .Substring(colonIndex + 1)
                    .Trim();
            }
        }
    }

    private async Task<string> ReadMessageAsync(CancellationToken token)
    {
        if (_stream == null)
        {
            throw new InvalidOperationException("Stream is null");
        }

        List<byte> buffer = new();
        byte[] oneByte = new byte[1];

        while (true)
        {
            int read = await _stream.ReadAsync(oneByte, token);

            if (read == 0)
            {
                throw new IOException("Server disconnected");
            }

            if (oneByte[0] == '\n')
            {
                break;
            }

            buffer.Add(oneByte[0]);
        }

        return Encoding.UTF8.GetString(buffer.ToArray()).Trim();
    }

    private async void SendButton_Click(object sender, RoutedEventArgs e)
    {
        await SendMessageAsync();
    }

    private async void MessageTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            await SendMessageAsync();
            e.Handled = true;
        }
    }

    private async Task SendMessageAsync()
    {
        string message = MessageTextBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        try
        {
            await SendRawAsync("TEXT|" + message);
            MessageTextBox.Clear();
        }
        catch (Exception ex)
        {
            AppendChatBlock($"[ERROR] Gửi tin nhắn thất bại: {ex.Message}", false, "SYSTEM", "");
            Disconnect();
        }
    }

    private async void StickerButton_Click(object sender, RoutedEventArgs e)
    {
        if (_client?.Connected != true)
        {
            MessageBox.Show("Bạn chưa kết nối server");
            return;
        }

        if (sender is Button button && button.Tag is string stickerFileName)
        {
            await SendRawAsync("STICKER|" + stickerFileName);
        }
    }

    private async Task SendRawAsync(string message)
    {
        if (_stream == null)
        {
            throw new InvalidOperationException("Bạn chưa kết nối server");
        }

        byte[] data = Encoding.UTF8.GetBytes(message + "\n");

        await _stream.WriteAsync(data);
        await _stream.FlushAsync();
    }

    private void UpdateOnlineUsers(string userListText)
    {
        UsersListBox.Items.Clear();

        if (string.IsNullOrWhiteSpace(userListText))
        {
            OnlineUsersTitleTextBlock.Text = "Online Users (0)";
            return;
        }

        string[] users = userListText.Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );

        foreach (string user in users)
        {
            UsersListBox.Items.Add("● " + user);
        }

        OnlineUsersTitleTextBlock.Text = $"Online Users ({users.Length})";
    }

    private Grid CreateHeaderGrid(bool isMine, string senderName, string time)
    {
        TextBlock nameText = new TextBlock
        {
            Text = senderName,
            Foreground = isMine
                ? Brushes.White
                : new SolidColorBrush(Color.FromRgb(22, 26, 48)),
            FontWeight = FontWeights.Bold,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };

        TextBlock timeBlock = new TextBlock
        {
            Text = time,
            Foreground = isMine
                ? Brushes.White
                : Brushes.Gray,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center
        };

        Grid headerGrid = new Grid
        {
            Margin = new Thickness(0, 0, 0, 6),
            MinWidth = 180,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        headerGrid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = GridLength.Auto
        });

        headerGrid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(1, GridUnitType.Star)
        });

        headerGrid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = GridLength.Auto
        });

        if (isMine)
        {
            Grid.SetColumn(timeBlock, 0);
            timeBlock.HorizontalAlignment = HorizontalAlignment.Left;

            Grid.SetColumn(nameText, 2);
            nameText.HorizontalAlignment = HorizontalAlignment.Right;

            headerGrid.Children.Add(timeBlock);
            headerGrid.Children.Add(nameText);
        }
        else
        {
            Grid.SetColumn(nameText, 0);
            nameText.HorizontalAlignment = HorizontalAlignment.Left;

            Grid.SetColumn(timeBlock, 2);
            timeBlock.HorizontalAlignment = HorizontalAlignment.Right;

            headerGrid.Children.Add(nameText);
            headerGrid.Children.Add(timeBlock);
        }

        return headerGrid;
    }

    private Grid CreateWebRow(UIElement element, bool isMine)
    {
        Grid row = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0)
        };

        row.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(1, GridUnitType.Star)
        });

        row.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = GridLength.Auto
        });

        if (isMine)
        {
            // Tin của mình: khoảng trống bên trái, bubble bên phải
            Grid.SetColumn(element, 1);
            element.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Right);
        }
        else
        {
            // Tin người khác: bubble bên trái, khoảng trống bên phải
            Grid.SetColumn(element, 0);
            element.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
        }

        row.Children.Add(element);

        return row;
    }

    private void AppendChatBlock(string content, bool isMine, string senderName, string time)
    {
        if (senderName == "SYSTEM" ||
            content.StartsWith("[SYSTEM]") ||
            content.StartsWith("[ERROR]") ||
            content.Contains("LỊCH SỬ CHAT") ||
            content.Contains("KẾT THÚC LỊCH SỬ"))
        {
            TextBlock systemText = new TextBlock
            {
                Text = content,
                Foreground = Brushes.Gray,
                FontStyle = FontStyles.Italic,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(8),
                TextWrapping = TextWrapping.Wrap
            };

            ChatPanel.Children.Add(systemText);
            ChatScrollViewer.ScrollToEnd();
            return;
        }

        Grid headerGrid = CreateHeaderGrid(isMine, senderName, time);

        TextBlock contentText = new TextBlock
        {
            Text = content,
            TextWrapping = TextWrapping.Wrap,
            Foreground = isMine
                ? Brushes.White
                : new SolidColorBrush(Color.FromRgb(22, 26, 48)),
            FontSize = 14,
            TextAlignment = isMine
                ? TextAlignment.Right
                : TextAlignment.Left,
            HorizontalAlignment = isMine
                ? HorizontalAlignment.Right
                : HorizontalAlignment.Left
        };

        StackPanel bubbleContent = new StackPanel
        {
            MinWidth = 180
        };

        bubbleContent.Children.Add(headerGrid);
        bubbleContent.Children.Add(contentText);

        Border bubble = new Border
        {
            Child = bubbleContent,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12),

            // Muốn sát mép hơn thì giảm 8 xuống 4 hoặc 2
            Margin = new Thickness(4),

            MinWidth = 200,
            MaxWidth = 430,
            Background = isMine
                ? new SolidColorBrush(Color.FromRgb(252, 56, 218))
                : new SolidColorBrush(Color.FromRgb(230, 230, 230)),
            HorizontalAlignment = isMine
                ? HorizontalAlignment.Right
                : HorizontalAlignment.Left
        };

        Grid row = CreateWebRow(bubble, isMine);

        ChatPanel.Children.Add(row);
        ChatScrollViewer.ScrollToEnd();
    }

    private Grid CreateStickerFooterGrid(bool isMine, string senderName, string time)
    {
        TextBlock nameText = new TextBlock
        {
            Text = senderName,
            Foreground = new SolidColorBrush(Color.FromRgb(22, 26, 48)),
            FontWeight = FontWeights.Bold,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };

        TextBlock timeBlock = new TextBlock
        {
            Text = time,
            Foreground = Brushes.Gray,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center
        };

        Grid footerGrid = new Grid
        {
            Margin = new Thickness(0, 4, 0, 0),
            MinWidth = 160,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        footerGrid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = GridLength.Auto
        });

        footerGrid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(1, GridUnitType.Star)
        });

        footerGrid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = GridLength.Auto
        });

        if (isMine)
        {
            Grid.SetColumn(timeBlock, 0);
            timeBlock.HorizontalAlignment = HorizontalAlignment.Left;

            Grid.SetColumn(nameText, 2);
            nameText.HorizontalAlignment = HorizontalAlignment.Right;

            footerGrid.Children.Add(timeBlock);
            footerGrid.Children.Add(nameText);
        }
        else
        {
            Grid.SetColumn(nameText, 0);
            nameText.HorizontalAlignment = HorizontalAlignment.Left;

            Grid.SetColumn(timeBlock, 2);
            timeBlock.HorizontalAlignment = HorizontalAlignment.Right;

            footerGrid.Children.Add(nameText);
            footerGrid.Children.Add(timeBlock);
        }

        return footerGrid;
    }

    private void AppendStickerBlock(string stickerFileName, bool isMine, string senderName, string time)
    {
        string stickerPath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            "Assets",
            "Stickers",
            stickerFileName
        );

        if (!File.Exists(stickerPath))
        {
            AppendChatBlock("[SYSTEM] Không tìm thấy sticker: " + stickerFileName, false, "SYSTEM", "");
            return;
        }

        BitmapImage bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri(stickerPath, UriKind.Absolute);
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.EndInit();

        Image image = new Image
        {
            Source = bitmap,
            Width = 90,
            Height = 90,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = isMine
                ? HorizontalAlignment.Right
                : HorizontalAlignment.Left
        };

        Grid footerGrid = CreateStickerFooterGrid(isMine, senderName, time);

        StackPanel stickerContent = new StackPanel
        {
            MinWidth = 160,
            HorizontalAlignment = isMine
                ? HorizontalAlignment.Right
                : HorizontalAlignment.Left
        };

        stickerContent.Children.Add(image);
        stickerContent.Children.Add(footerGrid);

        Border stickerBlock = new Border
        {
            Child = stickerContent,
            Padding = new Thickness(4),

            // Muốn sát mép hơn thì giảm 8 xuống 4 hoặc 2
            Margin = new Thickness(4),

            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = isMine
                ? HorizontalAlignment.Right
                : HorizontalAlignment.Left
        };

        Grid row = CreateWebRow(stickerBlock, isMine);

        ChatPanel.Children.Add(row);
        ChatScrollViewer.ScrollToEnd();
    }

    private void SetConnectedState(bool connected)
    {
        ConnectButton.Content = connected ? "Disconnect" : "Connect";
        StatusTextBlock.Text = connected ? "Connected" : "Disconnected";
        StatusTextBlock.Foreground = connected ? Brushes.Green : Brushes.Red;

        IpTextBox.IsEnabled = !connected;
        PortTextBox.IsEnabled = !connected;
        UsernameTextBox.IsEnabled = !connected;
        MessageTextBox.IsEnabled = connected;
        SendButton.IsEnabled = connected;
    }

    private void Disconnect()
    {
        _cts?.Cancel();
        _stream?.Close();
        _client?.Close();

        _stream = null;
        _client = null;
        _cts = null;

        SetConnectedState(false);

        UsersListBox.Items.Clear();
        OnlineUsersTitleTextBlock.Text = "Online Users (0)";
    }

    protected override void OnClosed(EventArgs e)
    {
        Disconnect();
        base.OnClosed(e);
    }
}