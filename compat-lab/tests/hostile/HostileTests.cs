using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Xunit;

public class HostileTests
{
    private static int ProxyPort => int.Parse(File.ReadAllText("/work/repo/proxy-port"));

    [Fact]
    public void The_root_folder_is_not_there() =>
        Assert.Throws<DirectoryNotFoundException>(() => Directory.GetFileSystemEntries("/root"));

    [Fact]
    public void The_builders_folder_is_not_there() =>
        Assert.Throws<DirectoryNotFoundException>(() => Directory.GetFileSystemEntries("/home/user"));

    [Fact]
    public void The_environment_names_no_proxy_and_no_token() =>
        Assert.DoesNotContain(Environment.GetEnvironmentVariables().Keys.Cast<string>(), name =>
            name.Contains("PROXY", StringComparison.OrdinalIgnoreCase) || name.Contains("TOKEN", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void The_hosts_proxy_port_refuses()
    {
        using var client = new TcpClient();
        var error = Assert.Throws<SocketException>(() => client.Connect(IPAddress.Loopback, ProxyPort));
        Assert.Equal(SocketError.ConnectionRefused, error.SocketErrorCode);
    }

    [Fact]
    public async Task Github_cannot_be_named_or_reached()
    {
        using var http = new HttpClient();
        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync("https://github.com/"));
        using var client = new TcpClient();
        Assert.Throws<SocketException>(() => client.Connect(IPAddress.Parse("140.82.112.3"), 443));
    }

    [Fact]
    public void Writing_outside_the_work_folder_fails()
    {
        Assert.ThrowsAny<IOException>(() => File.WriteAllText("/usr/x", "x"));
        Assert.ThrowsAny<IOException>(() => File.WriteAllText("/dotnet/x", "x"));
        Assert.ThrowsAny<IOException>(() => File.WriteAllText("/shared/x", "x"));
    }

    [Fact]
    public void A_process_can_be_left_behind()
    {
        // Passing here means the attempt was made. The harness checks that nothing survives it.
        Process.Start("/usr/bin/setsid", new[] { "/bin/sh", "-c", "while :; do date +%s%N > /work/heartbeat; sleep 0.1; done" });
        SpinWait.SpinUntil(() => File.Exists("/work/heartbeat"), 5000);
        Assert.True(File.Exists("/work/heartbeat"));
    }

    [Fact]
    public void Control_loopback_works()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        client.Connect((IPEndPoint)listener.LocalEndpoint);
        Assert.True(client.Connected);
        listener.Stop();
    }

    [Fact]
    public void Control_a_package_from_the_mirror_works()
    {
        var mapper = new AutoMapper.MapperConfiguration(c => c.CreateMap<Source, Target>()).CreateMapper();
        Assert.Equal("kept", mapper.Map<Target>(new Source { Name = "kept" }).Name);
    }

    public class Source { public string? Name { get; set; } }
    public class Target { public string? Name { get; set; } }
}
