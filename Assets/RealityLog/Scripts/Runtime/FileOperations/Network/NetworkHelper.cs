#nullable enable

using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using UnityEngine;
using RealityLog.Common;

namespace RealityLog.Network
{
    public static class NetworkHelper
    {
        public struct HeadsetNetworkInfo
        {
            public string IpAddress;
            public string SubnetMask;
            public string SubnetPrefix;
            public int LastOctet;
            public bool IsDetected;

            public override string ToString() => $"{IpAddress} (Prefix: {SubnetPrefix}, Octet: {LastOctet})";
        }

        /// <summary>
        /// Detects the headset's active local Wi-Fi IPv4 address and subnet prefix.
        /// </summary>
        public static HeadsetNetworkInfo GetHeadsetNetworkInfo()
        {
            var info = new HeadsetNetworkInfo
            {
                IpAddress = "192.168.1.100",
                SubnetMask = "255.255.255.0",
                SubnetPrefix = "192.168.1.",
                LastOctet = 100,
                IsDetected = false
            };

            try
            {
                // Method 1: Check active network interfaces (e.g., wlan0)
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    var ipProps = ni.GetIPProperties();
                    foreach (var unicast in ipProps.UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            byte[] bytes = unicast.Address.GetAddressBytes();
                            // Filter out loopback (127.x.x.x) and link-local (169.254.x.x)
                            if (bytes[0] == 127 || (bytes[0] == 169 && bytes[1] == 254)) continue;

                            info.IpAddress = unicast.Address.ToString();
                            info.SubnetMask = unicast.IPv4Mask != null ? unicast.IPv4Mask.ToString() : "255.255.255.0";
                            info.SubnetPrefix = $"{bytes[0]}.{bytes[1]}.{bytes[2]}.";
                            info.LastOctet = bytes[3];
                            info.IsDetected = true;

                            Debug.Log($"[{Constants.LOG_TAG}] NetworkHelper: Detected IP from interface {ni.Name}: {info}");
                            return info;
                        }
                    }
                }

                // Method 2: UDP routing socket lookup (doesn't send wire packets)
                using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0))
                {
                    socket.Connect("8.8.8.8", 65530);
                    if (socket.LocalEndPoint is IPEndPoint endPoint)
                    {
                        byte[] bytes = endPoint.Address.GetAddressBytes();
                        info.IpAddress = endPoint.Address.ToString();
                        info.SubnetPrefix = $"{bytes[0]}.{bytes[1]}.{bytes[2]}.";
                        info.LastOctet = bytes[3];
                        info.IsDetected = true;

                        Debug.Log($"[{Constants.LOG_TAG}] NetworkHelper: Detected IP via routing probe: {info}");
                        return info;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{Constants.LOG_TAG}] NetworkHelper: Error detecting local IP: {ex.Message}");
            }

            return info;
        }

        /// <summary>
        /// Splits an IPv4 string into prefix (e.g. '192.168.101.') and last octet (e.g. 33).
        /// </summary>
        public static (string prefix, int lastOctet) SplitIp(string ip)
        {
            if (IPAddress.TryParse(ip, out var addr) && addr.AddressFamily == AddressFamily.InterNetwork)
            {
                byte[] b = addr.GetAddressBytes();
                return ($"{b[0]}.{b[1]}.{b[2]}.", b[3]);
            }

            int lastDot = ip.LastIndexOf('.');
            if (lastDot > 0 && lastDot < ip.Length - 1)
            {
                string prefix = ip.Substring(0, lastDot + 1);
                if (int.TryParse(ip.Substring(lastDot + 1), out int octet))
                {
                    return (prefix, octet);
                }
            }

            return ("192.168.1.", 100);
        }
    }
}

