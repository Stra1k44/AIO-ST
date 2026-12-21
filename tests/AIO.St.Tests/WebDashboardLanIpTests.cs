using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using AIO.St.Core.Services;
using Xunit;

namespace AIO.St.Tests;

public class WebDashboardLanIpTests
{
    private static WebDashboardService.LanAdapterCandidate Candidate(
        string name,
        string ip,
        NetworkInterfaceType type = NetworkInterfaceType.Ethernet,
        OperationalStatus status = OperationalStatus.Up,
        string? description = null) =>
        new(name, description ?? string.Empty, type, status, new[] { ip });

    [Theory]
    [InlineData("Kerio Virtual Network Adapter")]
    [InlineData("Kerio Virtual Network")]
    [InlineData("Parsec Virtual Display Adapter")]
    [InlineData("WAN Miniport (IKEv2)")]
    [InlineData("WAN Miniport (IP)")]
    [InlineData("WAN Miniport (PPPOE)")]
    [InlineData("WAN Miniport (PPTP)")]
    [InlineData("WAN Miniport (SSTP)")]
    [InlineData("Microsoft Kernel Debug Network Adapter")]
    [InlineData("Hyper-V Virtual Ethernet Adapter")]
    [InlineData("vEthernet (Default Switch)")]
    [InlineData("vEthernet (WSL)")]
    [InlineData("WSL")]
    [InlineData("Microsoft Loopback Adapter")]
    [InlineData("Bluetooth Device (Personal Area Network)")]
    [InlineData("VMware Network Adapter VMnet8")]
    [InlineData("VirtualBox Host-Only Network")]
    [InlineData("Teredo Tunneling Pseudo-Interface")]
    [InlineData("Microsoft ISATAP Adapter")]
    public void IsVirtualAdapterName_TrueForVirtualAndNonLan(string name)
    {
        Assert.True(WebDashboardService.IsVirtualAdapterName(name));
    }

    [Theory]
    [InlineData("Ethernet")]
    [InlineData("Ethernet 2")]
    [InlineData("Realtek Gaming 2.5GbE Family Controller")]
    [InlineData("Wi-Fi")]
    [InlineData("Intel(R) Wi-Fi 6E AX211 160MHz")]
    [InlineData("Беспроводная сеть")]
    [InlineData("")]
    [InlineData(null)]
    public void IsVirtualAdapterName_FalseForPhysicalAdapters(string? name)
    {
        Assert.False(WebDashboardService.IsVirtualAdapterName(name));
    }

    [Fact]
    public void SelectLanIPv4s_VirtualAdaptersExcluded_PhysicalChosen()
    {
        var adapters = new[]
        {
            Candidate("Kerio Virtual Network Adapter", "192.168.1.10"),
            Candidate("Parsec Virtual Display Adapter", "192.168.1.11"),
            Candidate("WAN Miniport (IKEv2)", "192.168.1.12", NetworkInterfaceType.Tunnel),
            Candidate("Microsoft Kernel Debug Network Adapter", "192.168.1.13"),
            Candidate("vEthernet (Default Switch)", "172.22.128.1", description: "Hyper-V Virtual Ethernet Adapter"),
            Candidate("vEthernet (WSL)", "172.24.16.1"),
            Candidate("Microsoft Loopback Adapter", "192.168.1.14", NetworkInterfaceType.Loopback),
            Candidate("Bluetooth Device (Personal Area Network)", "192.168.1.15"),
            Candidate("VMware Network Adapter VMnet8", "192.168.56.1"),
            Candidate("VirtualBox Host-Only Network", "192.168.56.2"),
            Candidate("Teredo Tunneling Pseudo-Interface", "192.168.1.16", NetworkInterfaceType.Tunnel),
            Candidate("Microsoft ISATAP Adapter", "192.168.1.17", NetworkInterfaceType.Tunnel),
            Candidate("Ethernet", "192.168.1.100", description: "Realtek Gaming 2.5GbE Family Controller")
        };

        var ips = WebDashboardService.SelectLanIPv4s(adapters);

        Assert.Equal(new[] { "192.168.1.100" }, ips);
    }

    [Fact]
    public void SelectLanIPv4s_MultiplePhysicalAdapters_AllReturnedBestFirst()
    {
        var adapters = new[]
        {
            Candidate("Ethernet", "172.20.5.10"),
            Candidate("Wi-Fi", "10.0.0.25", NetworkInterfaceType.Wireless80211),
            Candidate("Ethernet 2", "192.168.88.187")
        };

        var ips = WebDashboardService.SelectLanIPv4s(adapters);

        Assert.Equal(new[] { "192.168.88.187", "10.0.0.25", "172.20.5.10" }, ips);
    }

    [Fact]
    public void SelectLanIPv4s_IgnoresDownLoopbackApipaAndPublicFallback()
    {
        var adapters = new[]
        {
            Candidate("Ethernet", "192.168.1.100", status: OperationalStatus.Down),
            Candidate("Loopback", "127.0.0.1", NetworkInterfaceType.Loopback),
            Candidate("Ethernet 2", "169.254.10.20"),
            Candidate("Ethernet 3", "8.8.4.4")
        };

        var ips = WebDashboardService.SelectLanIPv4s(adapters);

        // Only the non-virtual physical public address remains as a last-resort fallback.
        Assert.Equal(new[] { "8.8.4.4" }, ips);

        var noPublic = WebDashboardService.SelectLanIPv4s(new[]
        {
            Candidate("Ethernet 2", "169.254.10.20"),
            Candidate("Ethernet", "192.168.1.100", status: OperationalStatus.Down)
        });
        Assert.Empty(noPublic);
    }

    [Fact]
    public void SelectLanIPv4s_EmptyAndNull_DoNotThrow()
    {
        Assert.Empty(WebDashboardService.SelectLanIPv4s(null));
        Assert.Empty(WebDashboardService.SelectLanIPv4s(Array.Empty<WebDashboardService.LanAdapterCandidate>()));
        var emptyIps = new WebDashboardService.LanAdapterCandidate(
            "Ethernet", "Realtek", NetworkInterfaceType.Ethernet, OperationalStatus.Up, Array.Empty<string>());
        Assert.Empty(WebDashboardService.SelectLanIPv4s(new[] { emptyIps }));
    }

    [Fact]
    public void SelectLanIPv4s_DeprioritizesNonPhysicalTypes()
    {
        var adapters = new[]
        {
            Candidate("Ethernet", "192.168.1.200", NetworkInterfaceType.Wireless80211),
            Candidate("Some Other Lan", "192.168.1.50", NetworkInterfaceType.Atm)
        };

        var ips = WebDashboardService.SelectLanIPv4s(adapters);

        Assert.Equal(new[] { "192.168.1.200", "192.168.1.50" }, ips);
    }

    [Fact]
    public void GetLocalIPv4s_RealAdapters_ReturnValidNonLoopbackAddresses()
    {
        var ips = WebDashboardService.GetLocalIPv4s();
        Assert.NotNull(ips);
        foreach (var ip in ips)
        {
            Assert.True(System.Net.IPAddress.TryParse(ip, out var parsed));
            Assert.False(System.Net.IPAddress.IsLoopback(parsed!));
            Assert.False(ip.StartsWith("169.254.", StringComparison.Ordinal));
        }
        var primary = WebDashboardService.GetLocalIPv4();
        if (ips.Count == 0) Assert.Equal(string.Empty, primary);
        else Assert.Equal(ips[0], primary);
    }
}
