using Microsoft.Data.SqlClient;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ChatGroupServer;

internal class Program
{
    private static readonly List<ClientHandler> Clients = new();
    private static readonly object LockObj = new();

    private static readonly string ConnectionString =
        "Server=localhost;Database=ChatGroupDb;Trusted_Connection=True;TrustServerCertificate=True;";

    private static async Task Main()
    {
        Console.OutputEncoding = Encoding.UTF8;

        Console.WriteLine("=== CHAT GROUP SERVER ===");
        Console.Write("Nhập IP server, ví dụ 127.0.0.1 hoặc 0.0.0.0: ");
        string ipText = Console.ReadLine()?.Trim() ?? "127.0.0.1";

        Console.Write("Nhập port, ví dụ 5000: ");
        string portText = Console.ReadLine()?.Trim() ?? "5000";

        if (!IPAddress.TryParse(ipText, out IPAddress? ipAddress))
        {
            Console.WriteLine("IP không hợp lệ. Server dùng mặc định 127.0.0.1");
            ipAddress = IPAddress.Parse("127.0.0.1");
        }

        if (!int.TryParse(portText, out int port))
        {
            Console.WriteLine("Port không hợp lệ. Server dùng mặc định 5000");
            port = 5000;
        }

        TcpListener listener = new(ipAddress, port);
        listener.Start();

        Console.WriteLine($"Server đang chạy tại {ipAddress}:{port}");
        Console.WriteLine("Lịch sử chat được lưu trong database ChatGroupDb.");
        Console.WriteLine("Đang chờ client kết nối...");

        while (true)
        {
            TcpClient tcpClient = await listener.AcceptTcpClientAsync();

            ClientHandler client = new(
                tcpClient,
                RemoveClientAsync,
                BroadcastAsync,
                SendChatHistoryAsync,
                BroadcastUserListAsync
            );

            lock (LockObj)
            {
                Clients.Add(client);
            }

            _ = client.StartAsync();
        }
    }

    private static async Task BroadcastAsync(
        string message,
        ClientHandler? sender = null,
        string? clientId = null,
        string? username = null,
        string? content = null,
        string messageType = "TEXT")
    {
        List<ClientHandler> snapshot;

        lock (LockObj)
        {
            snapshot = Clients.ToList();
        }

        Console.WriteLine(message);

        if (!message.StartsWith("[SYSTEM]") &&
            !string.IsNullOrWhiteSpace(clientId) &&
            !string.IsNullOrWhiteSpace(username) &&
            !string.IsNullOrWhiteSpace(content))
        {
            await SaveMessageToDbAsync(clientId, username, content, messageType);
        }

        foreach (ClientHandler client in snapshot)
        {
            try
            {
                string senderClientId = clientId ?? "SYSTEM";

                string messageToSend;

                if (!string.IsNullOrWhiteSpace(username) &&
                    !string.IsNullOrWhiteSpace(content) &&
                    (messageType == "TEXT" || messageType == "STICKER"))
                {
                    string time = DateTime.Now.ToString("HH:mm:ss");

                    // Format mới:
                    // clientId|TEXT|username|time|content
                    // clientId|STICKER|username|time|stickerFileName
                    messageToSend = $"{senderClientId}|{messageType}|{username}|{time}|{content}";
                }
                else
                {
                    messageToSend = $"{senderClientId}|{messageType}|{message}";
                }

                await client.SendAsync(messageToSend);
            }
            catch
            {
                await RemoveClientAsync(client);
            }
        }
    }

    private static async Task BroadcastUserListAsync()
    {
        List<ClientHandler> snapshot;

        lock (LockObj)
        {
            snapshot = Clients.ToList();
        }

        List<string> usernames = snapshot
            .Select(c => c.Username)
            .Where(name => !string.IsNullOrWhiteSpace(name) && name != "Unknown")
            .Distinct()
            .ToList();

        string userListMessage = "SYSTEM|USERLIST|" + string.Join(",", usernames);

        foreach (ClientHandler client in snapshot)
        {
            try
            {
                await client.SendAsync(userListMessage);
            }
            catch
            {
                await RemoveClientAsync(client);
            }
        }
    }

    private static async Task SaveMessageToDbAsync(
        string clientId,
        string username,
        string content,
        string messageType)
    {
        await using SqlConnection connection = new(ConnectionString);
        await connection.OpenAsync();

        string sql = @"
            INSERT INTO ChatMessages (ClientId, Username, Content, SentAt, MessageType)
            VALUES (@ClientId, @Username, @Content, @SentAt, @MessageType)
        ";

        await using SqlCommand command = new(sql, connection);

        command.Parameters.AddWithValue("@ClientId", clientId);
        command.Parameters.AddWithValue("@Username", username);
        command.Parameters.AddWithValue("@Content", content);
        command.Parameters.AddWithValue("@SentAt", DateTime.Now);
        command.Parameters.AddWithValue("@MessageType", messageType);

        await command.ExecuteNonQueryAsync();
    }

    private static async Task SendChatHistoryAsync(ClientHandler client)
    {
        await using SqlConnection connection = new(ConnectionString);
        await connection.OpenAsync();

        string sql = @"
            SELECT ClientId, Username, Content, SentAt, MessageType
            FROM ChatMessages
            ORDER BY SentAt ASC
        ";

        await using SqlCommand command = new(sql, connection);
        await using SqlDataReader reader = await command.ExecuteReaderAsync();

        bool hasHistory = false;

        while (await reader.ReadAsync())
        {
            hasHistory = true;

            string clientId = reader.GetString(0);
            string username = reader.GetString(1);
            string content = reader.GetString(2);
            DateTime sentAt = reader.GetDateTime(3);
            string messageType = reader.GetString(4);

            if (messageType == "STICKER")
            {
                await client.SendAsync($"{clientId}|STICKER|{content}");
            }
            else
            {
                string message = $"{sentAt:HH:mm:ss} | {username} | {content}";
                await client.SendAsync($"{clientId}|TEXT|{message}");
            }
        }

        if (!hasHistory)
        {
            await client.SendAsync("SYSTEM|TEXT|[SYSTEM] Chưa có lịch sử chat.");
        }
    }

    private static Task RemoveClientAsync(ClientHandler client)
    {
        lock (LockObj)
        {
            Clients.Remove(client);
        }

        client.Close();
        return Task.CompletedTask;
    }
}

internal class ClientHandler
{
    private readonly TcpClient _tcpClient;
    private readonly NetworkStream _stream;
    private readonly Func<ClientHandler, Task> _removeClient;
    private readonly Func<string, ClientHandler?, string?, string?, string?, string, Task> _broadcast;
    private readonly Func<ClientHandler, Task> _sendChatHistory;
    private readonly Func<Task> _broadcastUserList;

    private string _clientId = "";
    private string _username = "Unknown";

    public string Username => _username;

    public ClientHandler(
        TcpClient tcpClient,
        Func<ClientHandler, Task> removeClient,
        Func<string, ClientHandler?, string?, string?, string?, string, Task> broadcast,
        Func<ClientHandler, Task> sendChatHistory,
        Func<Task> broadcastUserList)
    {
        _tcpClient = tcpClient;
        _stream = tcpClient.GetStream();
        _removeClient = removeClient;
        _broadcast = broadcast;
        _sendChatHistory = sendChatHistory;
        _broadcastUserList = broadcastUserList;
    }

    public async Task StartAsync()
    {
        try
        {
            string loginInfo = await ReadMessageAsync();

            string[] loginParts = loginInfo.Split('|', 2);

            if (loginParts.Length == 2)
            {
                _clientId = loginParts[0].Trim();
                _username = loginParts[1].Trim();
            }
            else
            {
                _clientId = Guid.NewGuid().ToString();
                _username = loginInfo.Trim();
            }

            await _sendChatHistory(this);

            await _broadcast(
                $"[SYSTEM] {_username} đã tham gia phòng chat.",
                this,
                null,
                null,
                null,
                "TEXT"
            );

            await _broadcastUserList();

            while (_tcpClient.Connected)
            {
                string rawMessage = await ReadMessageAsync();

                if (string.IsNullOrWhiteSpace(rawMessage))
                {
                    continue;
                }

                string[] msgParts = rawMessage.Split('|', 2);

                string messageType = "TEXT";
                string content = rawMessage;

                if (msgParts.Length == 2)
                {
                    messageType = msgParts[0].Trim().ToUpper();
                    content = msgParts[1];
                }

                if (messageType == "STICKER")
                {
                    await _broadcast(
                        content,
                        this,
                        _clientId,
                        _username,
                        content,
                        "STICKER"
                    );
                }
                else
                {
                    string fullMessage = $"[{DateTime.Now:HH:mm:ss}] {_username}: {content}";

                    await _broadcast(
                        fullMessage,
                        this,
                        _clientId,
                        _username,
                        content,
                        "TEXT"
                    );
                }
            }
        }
        catch
        {

        }
        finally
        {
            await _broadcast(
                $"[SYSTEM] {_username} đã rời phòng chat.",
                this,
                null,
                null,
                null,
                "TEXT"
            );

            await _removeClient(this);

            await _broadcastUserList();
        }
    }

    public async Task SendAsync(string message)
    {
        byte[] data = Encoding.UTF8.GetBytes(message + "\n");

        await _stream.WriteAsync(data);
        await _stream.FlushAsync();
    }

    private async Task<string> ReadMessageAsync()
    {
        List<byte> buffer = new();
        byte[] oneByte = new byte[1];

        while (true)
        {
            int read = await _stream.ReadAsync(oneByte);

            if (read == 0)
            {
                throw new IOException("Client disconnected");
            }

            if (oneByte[0] == '\n')
            {
                break;
            }

            buffer.Add(oneByte[0]);
        }

        return Encoding.UTF8.GetString(buffer.ToArray()).Trim();
    }

    public void Close()
    {
        _stream.Close();
        _tcpClient.Close();
    }
}