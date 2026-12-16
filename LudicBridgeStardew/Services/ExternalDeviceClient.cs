using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using LudicBridgeStardew.Models;
using StardewModdingAPI;
using StardewValley;

namespace LudicBridgeStardew.Services
{
    /// <summary>
    /// Handles auto-pairing and outgoing HTTP POST events to the paired external device.
    /// </summary>
    public class ExternalDeviceClient
    {
        private readonly HttpClient _httpClient;
        private readonly IMonitor _monitor;
        private readonly Func<GlobalModData> _getGlobalData;
        private readonly object _dataLock;
        private readonly Action _saveGlobalData;
        private readonly Action<Func<string?>> _enqueueMainThreadAction;
        private readonly Action<string, Item> _showItemHudMessage;

        public ExternalDeviceClient(
            IMonitor monitor,
            Func<GlobalModData> getGlobalData,
            object dataLock,
            Action saveGlobalData,
            Action<Func<string?>> enqueueMainThreadAction,
            Action<string, Item> showItemHudMessage)
        {
            _monitor = monitor;
            _getGlobalData = getGlobalData;
            _dataLock = dataLock;
            _saveGlobalData = saveGlobalData;
            _enqueueMainThreadAction = enqueueMainThreadAction;
            _showItemHudMessage = showItemHudMessage;

            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(3)
            };
        }

        public bool IsPaired()
        {
            lock (_dataLock)
            {
                return !string.IsNullOrWhiteSpace(_getGlobalData().TargetIP);
            }
        }

        public string? GetTargetUrl()
        {
            lock (_dataLock)
            {
                GlobalModData data = _getGlobalData();
                if (string.IsNullOrWhiteSpace(data.TargetIP))
                    return null;

                return $"http://{data.TargetIP}:{data.TargetPort}/";
            }
        }

        public void TryAutoPair(HttpListenerRequest request)
        {
            try
            {
                IPAddress? remoteIp = request.RemoteEndPoint?.Address;
                if (remoteIp == null) return;

                if (remoteIp.IsIPv4MappedToIPv6)
                    remoteIp = remoteIp.MapToIPv4();

                if (IPAddress.IsLoopback(remoteIp)) return;

                string clientIp = remoteIp.ToString();
                if (string.IsNullOrWhiteSpace(clientIp)) return;

                int? requestedPort = null;
                string? portParam = request.QueryString["target_port"]
                    ?? request.QueryString["port"]
                    ?? request.Headers["X-Ludic-Port"];

                if (int.TryParse(portParam, out int parsedPort) && parsedPort > 0 && parsedPort <= 65535)
                {
                    requestedPort = parsedPort;
                }

                bool updated = false;
                lock (_dataLock)
                {
                    GlobalModData data = _getGlobalData();

                    if (!string.Equals(data.TargetIP, clientIp, StringComparison.OrdinalIgnoreCase))
                    {
                        data.TargetIP = clientIp;
                        updated = true;
                    }

                    if (requestedPort.HasValue && data.TargetPort != requestedPort.Value)
                    {
                        data.TargetPort = requestedPort.Value;
                        updated = true;
                    }

                    if (updated)
                    {
                        _saveGlobalData();
                    }
                }

                if (updated)
                {
                    _monitor.Log($"Auto-paired Ludic target updated to {GetTargetUrl()}", LogLevel.Info);
                }
            }
            catch (Exception ex)
            {
                _monitor.Log($"Auto-pair check failed: {ex.Message}", LogLevel.Trace);
            }
        }

        public void SendEvent(string eventName, object dataObj)
        {
            string? targetUrl = GetTargetUrl();
            if (string.IsNullOrEmpty(targetUrl))
            {
                _monitor.Log($"Skipping '{eventName}' event: external device is not paired yet.", LogLevel.Debug);
                return;
            }

            var payload = new { @event = eventName, data = dataObj };
            string jsonPayload = JsonSerializer.Serialize(payload);

            Task.Run(async () =>
            {
                try
                {
                    var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                    _monitor.Log($"Sending '{eventName}' event to {targetUrl}...", LogLevel.Trace);
                    await _httpClient.PostAsync(targetUrl, content);
                }
                catch (Exception ex)
                {
                    _monitor.Log($"Network failure during '{eventName}': {ex.Message}", LogLevel.Warn);
                }
            });
        }

        public void SendItemFromInventory(Item itemToSend)
        {
            var payload = new
            {
                @event = "StoreItemFromInventory",
                data = new
                {
                    id = itemToSend.ItemId,
                    name = itemToSend.DisplayName,
                    qty = itemToSend.Stack
                }
            };

            string jsonPayload = JsonSerializer.Serialize(payload);

            Task.Run(async () =>
            {
                bool shouldRevert = false;
                try
                {
                    string? targetUrl = GetTargetUrl();
                    if (string.IsNullOrEmpty(targetUrl))
                    {
                        shouldRevert = true;
                        _monitor.Log("Cannot send 'StoreItemFromInventory': external device is not paired yet. Reverting item...", LogLevel.Warn);
                    }
                    else
                    {
                        var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                        _monitor.Log($"Sending 'StoreItemFromInventory' event to {targetUrl}...", LogLevel.Trace);

                        HttpResponseMessage response = await _httpClient.PostAsync(targetUrl, content);

                        if (!response.IsSuccessStatusCode)
                        {
                            shouldRevert = true;
                            _monitor.Log($"Target returned HTTP {response.StatusCode}. Reverting item...", LogLevel.Warn);
                        }
                    }
                }
                catch (Exception ex)
                {
                    shouldRevert = true;
                    _monitor.Log($"Network failure during 'StoreItemFromInventory': {ex.Message}. Reverting item...", LogLevel.Warn);
                }

                if (shouldRevert)
                {
                    _enqueueMainThreadAction(() =>
                    {
                        if (Context.IsWorldReady)
                        {
                            Game1.playSound("cancel");
                            Game1.player.addItemByMenuIfNecessary(itemToSend);
                            _showItemHudMessage($"Device Error! Returned {itemToSend.Stack}x {itemToSend.DisplayName}.", itemToSend);
                        }
                        return null;
                    });
                }
            });
        }
    }
}
