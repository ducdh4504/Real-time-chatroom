# .NET Chat Group App

Project gồm 2 phần:

1. `ChatGroupServer`: Console App chạy server TCP.
2. `ChatGroupClient`: WPF App dùng để kết nối và chat nhóm.

## Yêu cầu

- Windows
- .NET 8 SDK
- Visual Studio 2022 hoặc Rider/VS Code có hỗ trợ .NET

WPF chỉ chạy trên Windows.

## Cách chạy Server

Mở terminal tại thư mục project:

```bash
dotnet run --project ChatGroupServer
```

Nhập IP và port, ví dụ:

```text
IP: 127.0.0.1
Port: 5000
```

Nếu muốn máy khác trong cùng mạng LAN kết nối, nhập IP LAN của máy server, ví dụ:

```text
IP: 192.168.1.10
Port: 5000
```

Hoặc dùng:

```text
IP: 0.0.0.0
Port: 5000
```

## Cách chạy Client

```bash
dotnet run --project ChatGroupClient
```

Sau đó nhập:

- IP: IP server
- Port: port server
- Name: tên client

Bấm `Connect`, rồi nhập tin nhắn và bấm `Send`.

## Test nhanh trên cùng máy

1. Chạy server với `127.0.0.1:5000`
2. Mở nhiều client WPF
3. Tất cả client dùng IP `127.0.0.1`, port `5000`
4. Gửi tin nhắn từ một client, các client khác sẽ nhận được
