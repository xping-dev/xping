// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Xping.History.Tests.Git;

/// <summary>
/// <c>git http-backend</c> behind a minimal HTTP/1.1 listener on <c>127.0.0.1</c> (Spec 026 §12):
/// records each request's headers and answers 401 on demand. <c>file://</c> sends no headers, so
/// only this can show what reaches the server. One request per connection.
/// </summary>
internal sealed class GitHttpServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly string _projectRoot;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    public GitHttpServer(HistoryRemote remote)
    {
        ArgumentNullException.ThrowIfNull(remote);
        _projectRoot = remote.Folder;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        int port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        Url = new Uri(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}/history.git"));
        _loop = Task.Run(AcceptAsync);
    }

    public Uri Url { get; }

    /// <summary>Every request's headers, in order; a name may repeat.</summary>
    public ConcurrentQueue<IReadOnlyList<KeyValuePair<string, string>>> Requests { get; } = new();

    /// <summary>Answer every request with 401.</summary>
    public bool Reject { get; set; }

    public static IEnumerable<string> Authorizations(IReadOnlyList<KeyValuePair<string, string>> request) =>
        request.Where(h => h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)).Select(h => h.Value);

    public static bool Has(IReadOnlyList<KeyValuePair<string, string>> request, string name) =>
        request.Any(h => h.Key.Equals(name, StringComparison.OrdinalIgnoreCase));

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        _listener.Dispose();
        try
        {
            await _loop;
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }

        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }

            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                NetworkStream stream = client.GetStream();
                (string method, string target, List<KeyValuePair<string, string>> headers, byte[] body) = await ReadRequestAsync(stream);
                Requests.Enqueue(headers);
                if (Reject)
                {
                    await WriteAsync(stream, "401 Unauthorized", [new("WWW-Authenticate", "Basic realm=\"test\"")], []);
                    return;
                }

                await RunBackendAsync(stream, method, target, headers, body);
            }
            catch (Exception ex) when (ex is IOException or SocketException or InvalidOperationException)
            {
                // The client went away; git reports what it saw.
            }
        }
    }

    private async Task RunBackendAsync(NetworkStream stream, string method, string target, List<KeyValuePair<string, string>> headers, byte[] body)
    {
        int query = target.IndexOf('?', StringComparison.Ordinal);
        ProcessStartInfo start = new("git", "http-backend")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.Environment["GIT_PROJECT_ROOT"] = _projectRoot;
        start.Environment["GIT_HTTP_EXPORT_ALL"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = TestFolders.EmptyConfig;
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["REQUEST_METHOD"] = method;
        start.Environment["PATH_INFO"] = Uri.UnescapeDataString(query < 0 ? target : target[..query]);
        start.Environment["QUERY_STRING"] = query < 0 ? string.Empty : target[(query + 1)..];
        start.Environment["CONTENT_LENGTH"] = body.Length.ToString(CultureInfo.InvariantCulture);
        start.Environment["REMOTE_ADDR"] = "127.0.0.1";
        start.Environment["REMOTE_USER"] = "test";
        if (Header(headers, "content-type") is { } type)
            start.Environment["CONTENT_TYPE"] = type;
        if (Header(headers, "content-encoding") is { } encoding)
            start.Environment["HTTP_CONTENT_ENCODING"] = encoding;
        if (Header(headers, "git-protocol") is { } protocol)
            start.Environment["GIT_PROTOCOL"] = protocol;

        using Process process = Process.Start(start)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        Task<byte[]> output = ReadAllAsync(process.StandardOutput.BaseStream);
        await process.StandardInput.BaseStream.WriteAsync(body);
        process.StandardInput.Close();
        byte[] cgi = await output;
        await error;
        await process.WaitForExitAsync();

        int split = IndexOf(cgi, "\r\n\r\n"u8, out int separator);
        if (split < 0)
            split = IndexOf(cgi, "\n\n"u8, out separator);
        string head = Encoding.ASCII.GetString(cgi, 0, Math.Max(split, 0));
        string status = "200 OK";
        List<KeyValuePair<string, string>> responseHeaders = [];
        foreach (string line in head.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0)
                continue;

            string name = line[..colon].Trim();
            string value = line[(colon + 1)..].Trim();
            if (name.Equals("Status", StringComparison.OrdinalIgnoreCase))
                status = value;
            else
                responseHeaders.Add(new(name, value));
        }

        await WriteAsync(stream, status, responseHeaders, split < 0 ? cgi : cgi[(split + separator)..]);
    }

    private static async Task<(string Method, string Target, List<KeyValuePair<string, string>> Headers, byte[] Body)> ReadRequestAsync(NetworkStream stream)
    {
        List<byte> head = [];
        byte[] one = new byte[1];
        while (head.Count < 4 || !(head[^4] == '\r' && head[^3] == '\n' && head[^2] == '\r' && head[^1] == '\n'))
        {
            if (await stream.ReadAsync(one) == 0)
                throw new IOException("Connection closed.");
            head.Add(one[0]);
        }

        string[] lines = Encoding.ASCII.GetString([.. head]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        string[] requestLine = lines[0].Split(' ');
        List<KeyValuePair<string, string>> headers = [];
        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            headers.Add(new(line[..colon].Trim(), line[(colon + 1)..].Trim()));
        }

        if (Header(headers, "expect") is { } expect && expect.Equals("100-continue", StringComparison.OrdinalIgnoreCase))
            await stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray());

        byte[] body;
        if (Header(headers, "content-length") is { } length)
        {
            body = new byte[int.Parse(length, CultureInfo.InvariantCulture)];
            await stream.ReadExactlyAsync(body);
        }
        else if (Header(headers, "transfer-encoding") is { } encoding && encoding.Contains("chunked", StringComparison.OrdinalIgnoreCase))
        {
            body = await ReadChunkedAsync(stream);
        }
        else
        {
            body = [];
        }

        return (requestLine[0], requestLine[1], headers, body);
    }

    private static async Task<byte[]> ReadChunkedAsync(NetworkStream stream)
    {
        using MemoryStream body = new();
        while (true)
        {
            string sizeLine = await ReadLineAsync(stream);
            int size = int.Parse(sizeLine.Split(';')[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (size == 0)
            {
                while ((await ReadLineAsync(stream)).Length > 0)
                {
                }

                return body.ToArray();
            }

            byte[] chunk = new byte[size];
            await stream.ReadExactlyAsync(chunk);
            await body.WriteAsync(chunk);
            await ReadLineAsync(stream);
        }
    }

    private static async Task<string> ReadLineAsync(NetworkStream stream)
    {
        List<byte> line = [];
        byte[] one = new byte[1];
        while (true)
        {
            if (await stream.ReadAsync(one) == 0)
                throw new IOException("Connection closed.");
            if (one[0] == '\n')
                return Encoding.ASCII.GetString([.. line]).TrimEnd('\r');
            line.Add(one[0]);
        }
    }

    private static async Task WriteAsync(NetworkStream stream, string status, List<KeyValuePair<string, string>> headers, byte[] body)
    {
        StringBuilder head = new();
        head.Append("HTTP/1.1 ").Append(status).Append("\r\n");
        foreach ((string name, string value) in headers)
            head.Append(name).Append(": ").Append(value).Append("\r\n");
        head.Append(CultureInfo.InvariantCulture, $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()));
        await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    private static string? Header(List<KeyValuePair<string, string>> headers, string name) =>
        headers.Where(h => h.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value).FirstOrDefault();

    private static int IndexOf(byte[] data, ReadOnlySpan<byte> pattern, out int length)
    {
        length = pattern.Length;
        return data.AsSpan().IndexOf(pattern);
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using MemoryStream buffer = new();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }
}
