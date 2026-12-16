using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using LudicBridgeStardew.Models;
using LudicBridgeStardew.Services;
using LudicBridgeStardew.UI;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace LudicBridgeStardew
{
    /// <summary>
    /// SMAPI entry point for Ludic Bridge Stardew Valley.
    /// Coordinates global state, local HTTP server, external device client, and UI overlays.
    /// </summary>
    public class ModEntry : Mod
    {
        private readonly object _dataLock = new();
        private readonly ConcurrentQueue<Func<string?>> _actionQueue = new();

        private GlobalModData _globalData = new();
        private bool _hasUsedTimeRewindToday;

        private ExternalDeviceClient _deviceClient = null!;
        private LocalHttpServer _httpServer = null!;
        private DimensionalBagOverlay _dimensionalBagOverlay = null!;
        private TitleScreenOverlay _titleScreenOverlay = null!;

        public override void Entry(IModHelper helper)
        {
            // 1. Load global data (PlayTickets + auto-paired target IP & port)
            _globalData = helper.Data.ReadGlobalData<GlobalModData>("play_tickets") ?? new GlobalModData();
            if (_globalData.TargetPort <= 0)
                _globalData.TargetPort = 8080;

            // 2. Initialize services and UI overlays
            _deviceClient = new ExternalDeviceClient(
                this.Monitor,
                () => _globalData,
                _dataLock,
                SaveGlobalData,
                EnqueueMainThreadAction,
                ShowItemHudMessage
            );

            _httpServer = new LocalHttpServer(
                this.Monitor,
                _deviceClient,
                () => _globalData,
                SaveGlobalData,
                ExecuteOnMainThread,
                ShowItemHudMessage,
                () => _hasUsedTimeRewindToday,
                value => _hasUsedTimeRewindToday = value
            );

            _dimensionalBagOverlay = new DimensionalBagOverlay(helper, _deviceClient, ShowItemHudMessage);
            _titleScreenOverlay = new TitleScreenOverlay(helper, () => _globalData);

            string? initialTarget = _deviceClient.GetTargetUrl();
            this.Monitor.Log(
                initialTarget != null
                    ? $"Network target loaded (paired): {initialTarget}"
                    : "Network target not paired yet. Waiting for first request from external device...",
                LogLevel.Debug
            );

            // 3. Start local HTTP server
            _httpServer.Start();

            // 4. Subscribe to SMAPI game loop & input events
            helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
            helper.Events.GameLoop.DayStarted += OnDayStarted;
            helper.Events.GameLoop.DayEnding += OnDayEnding;
            helper.Events.Input.ButtonPressed += OnButtonPressed;
            helper.Events.Input.ButtonPressed += _dimensionalBagOverlay.OnInventoryDropClicked;

            // 5. Subscribe to UI rendering events
            helper.Events.Display.RenderingActiveMenu += _dimensionalBagOverlay.OnRenderingActiveMenu;
            helper.Events.Display.RenderedActiveMenu += _titleScreenOverlay.OnRenderedActiveMenu;
            helper.Events.Display.RenderedActiveMenu += _dimensionalBagOverlay.OnRenderedActiveMenu;
        }

        private void SaveGlobalData()
        {
            lock (_dataLock)
            {
                this.Helper.Data.WriteGlobalData("play_tickets", _globalData);
            }
        }

        private void EnqueueMainThreadAction(Func<string?> action)
        {
            _actionQueue.Enqueue(action);
        }

        private Task<string> ExecuteOnMainThread(Func<string> action)
        {
            var tcs = new TaskCompletionSource<string>();
            _actionQueue.Enqueue(() =>
            {
                try
                {
                    string result = action();
                    tcs.SetResult(result);
                }
                catch (Exception ex)
                {
                    tcs.SetResult(LocalHttpServer.CreateJsonResponse("error", null, $"Main thread execution failed: {ex.Message}"));
                }
                return null;
            });
            return tcs.Task;
        }

        private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
        {
            if (_actionQueue.TryDequeue(out Func<string?>? action))
            {
                action.Invoke();
            }
        }

        private void OnDayStarted(object? sender, DayStartedEventArgs e)
        {
            _hasUsedTimeRewindToday = false;

            if (_globalData.PlayTickets <= 0)
            {
                Game1.addHUDMessage(new HUDMessage("No Play Tickets remaining! Returning to reality...", 3));
                Game1.ExitToTitle();
            }
            else
            {
                _globalData.PlayTickets--;
                SaveGlobalData();
                Game1.addHUDMessage(new HUDMessage($"Consumed 1 Play Ticket. Remaining: {_globalData.PlayTickets}", 1));
            }
        }

        private void OnDayEnding(object? sender, DayEndingEventArgs e)
        {
            _deviceClient.SendEvent("DayEnding", new { money = Game1.player.Money, stamina = Game1.player.stamina });
        }

        private void OnButtonPressed(object? sender, ButtonPressedEventArgs e)
        {
            if (!Context.IsWorldReady || !Context.IsPlayerFree) return;

            if (e.Button == SButton.X)
            {
                if (!_deviceClient.IsPaired())
                {
                    Game1.playSound("cancel");
                    Game1.addHUDMessage(new HUDMessage("Device not paired yet! Send a request from your device first.", 3));
                    return;
                }

                const int price = 100;

                if (Game1.player.Money >= price)
                {
                    Game1.player.Money -= price;
                    Game1.playSound("purchase");
                    Game1.addHUDMessage(new HUDMessage($"Ordering item from External Device... (-{price}G)", 2));

                    _deviceClient.SendEvent("PurchaseRequest", new { money = Game1.player.Money, price_paid = price });
                }
                else
                {
                    Game1.playSound("error");
                    Game1.addHUDMessage(new HUDMessage("Not enough money to order!", 3));
                }
            }
        }

        private static void ShowItemHudMessage(string text, Item? item)
        {
            HUDMessage msg = new HUDMessage(text);
            if (item != null)
            {
                msg.messageSubject = item.getOne();
            }
            Game1.addHUDMessage(msg);
        }
    }
}
