using System;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using LudicBridgeStardew.Models;
using StardewModdingAPI;
using StardewValley;

namespace LudicBridgeStardew.Services
{
    /// <summary>
    /// Internal local HTTP server that receives commands from external devices (e.g., Ludic App, Tasker, or custom HTTP clients).
    /// </summary>
    public class LocalHttpServer
    {
        private HttpListener? _httpListener;
        private readonly IMonitor _monitor;
        private readonly ExternalDeviceClient _deviceClient;
        private readonly Func<GlobalModData> _getGlobalData;
        private readonly Action _saveGlobalData;
        private readonly Func<Func<string>, Task<string>> _executeOnMainThread;
        private readonly Action<string, Item> _showItemHudMessage;
        private readonly Func<bool> _getHasUsedTimeRewindToday;
        private readonly Action<bool> _setHasUsedTimeRewindToday;

        public LocalHttpServer(
            IMonitor monitor,
            ExternalDeviceClient deviceClient,
            Func<GlobalModData> getGlobalData,
            Action saveGlobalData,
            Func<Func<string>, Task<string>> executeOnMainThread,
            Action<string, Item> showItemHudMessage,
            Func<bool> getHasUsedTimeRewindToday,
            Action<bool> setHasUsedTimeRewindToday)
        {
            _monitor = monitor;
            _deviceClient = deviceClient;
            _getGlobalData = getGlobalData;
            _saveGlobalData = saveGlobalData;
            _executeOnMainThread = executeOnMainThread;
            _showItemHudMessage = showItemHudMessage;
            _getHasUsedTimeRewindToday = getHasUsedTimeRewindToday;
            _setHasUsedTimeRewindToday = setHasUsedTimeRewindToday;
        }

        public void Start()
        {
            _httpListener = new HttpListener();
            _httpListener.Prefixes.Add("http://+:8080/");
            _httpListener.Start();
            _monitor.Log("Local HTTP server started on http://localhost:8080/", LogLevel.Debug);

            Task.Run(async () =>
            {
                while (_httpListener != null && _httpListener.IsListening)
                {
                    try
                    {
                        HttpListenerContext context = await _httpListener.GetContextAsync();
                        _ = ProcessRequestAsync(context);
                    }
                    catch (Exception ex)
                    {
                        _monitor.Log($"HTTP server error: {ex.Message}", LogLevel.Error);
                    }
                }
            });
        }

        private async Task ProcessRequestAsync(HttpListenerContext context)
        {
            string responseString = "";
            try
            {
                _deviceClient.TryAutoPair(context.Request);

                string? action = context.Request.QueryString["action"];
                if (string.IsNullOrEmpty(action))
                {
                    responseString = CreateJsonResponse("error", null, "Parameter 'action' is required.");
                }
                else
                {
                    responseString = await RouteActionAsync(action, context.Request);
                }
            }
            catch (Exception ex)
            {
                responseString = CreateJsonResponse("error", null, ex.Message);
            }
            finally
            {
                byte[] buffer = Encoding.UTF8.GetBytes(responseString);
                context.Response.ContentLength64 = buffer.Length;
                context.Response.ContentType = "application/json";
                await context.Response.OutputStream.WriteAsync(buffer, 0, buffer.Length);
                context.Response.OutputStream.Close();
            }
        }

        private async Task<string> RouteActionAsync(string action, HttpListenerRequest request)
        {
            switch (action)
            {
                case "add_play_ticket":
                {
                    string? amountStr = request.QueryString["amount"];
                    if (!int.TryParse(amountStr, out int ticketAmount) || ticketAmount <= 0)
                        return CreateJsonResponse("error", null, "Parameter 'amount' is invalid or missing.");

                    return await _executeOnMainThread(() =>
                    {
                        GlobalModData data = _getGlobalData();
                        data.PlayTickets += ticketAmount;
                        _saveGlobalData();

                        // Play sound regardless of IsWorldReady so audio feedback works on both Title Screen and in-game.
                        Game1.playSound("reward");

                        // Guard HUD message behind IsWorldReady to prevent crashes on the Title Screen.
                        if (Context.IsWorldReady)
                        {
                            Game1.addHUDMessage(new HUDMessage($"Received {ticketAmount} Play Tickets from reality!", 1));
                        }

                        return CreateJsonResponse("ok", data.PlayTickets.ToString(), $"Successfully added {ticketAmount} Play Tickets.");
                    });
                }

                case "modify_money":
                {
                    string? moneyStr = request.QueryString["amount"];
                    if (!int.TryParse(moneyStr, out int amount))
                        return CreateJsonResponse("error", null, "Parameter 'amount' is invalid or missing.");

                    return await _executeOnMainThread(() =>
                    {
                        if (!Context.IsWorldReady)
                            return CreateJsonResponse("error", null, "Save file is not loaded yet.");

                        Game1.player.Money = Math.Max(0, Game1.player.Money + amount);

                        if (amount > 0)
                        {
                            Game1.playSound("money");
                            Game1.addHUDMessage(new HUDMessage($"Received {amount}G from External Device!", 2));
                        }
                        else if (amount < 0)
                        {
                            Game1.playSound("cancel");
                            Game1.addHUDMessage(new HUDMessage($"Sent {Math.Abs(amount)}G to External Device", 3));
                        }

                        string verb = amount >= 0 ? "added" : "deducted";
                        return CreateJsonResponse("ok", Game1.player.Money.ToString(), $"Successfully {verb} {Math.Abs(amount)}G.");
                    });
                }

                case "give_item":
                {
                    string? itemId = request.QueryString["id"];
                    string? qtyStr = request.QueryString["qty"];

                    if (string.IsNullOrEmpty(itemId)) itemId = "(O)395";
                    if (!int.TryParse(qtyStr, out int qty) || qty <= 0) qty = 1;

                    return await _executeOnMainThread(() =>
                    {
                        if (!Context.IsWorldReady)
                            return CreateJsonResponse("error", null, "Save file is not loaded yet.");

                        Item item = ItemRegistry.Create(itemId, qty);
                        Game1.player.addItemByMenuIfNecessary(item);
                        Game1.playSound("getNewSpecialItem");

                        _showItemHudMessage($"Received {qty}x {item.DisplayName} from Dimensional Bag", item);

                        return CreateJsonResponse("ok", null, $"Successfully extracted {qty}x {item.DisplayName} from the Dimensional Bag.");
                    });
                }

                case "store_active_item":
                {
                    string? qtyToStoreStr = request.QueryString["qty"];
                    if (!int.TryParse(qtyToStoreStr, out int qtyToStore) || qtyToStore <= 0) qtyToStore = 1;

                    return await _executeOnMainThread(() =>
                    {
                        if (!Context.IsWorldReady)
                            return CreateJsonResponse("error", null, "Save file is not loaded yet.");

                        Item? heldItem = Game1.player.CurrentItem;

                        if (heldItem == null)
                        {
                            Game1.playSound("error");
                            Game1.addHUDMessage(new HUDMessage("You are not holding any item to store!", 3));
                            return CreateJsonResponse("error", null, "Player is not holding any item.");
                        }

                        if (heldItem is StardewValley.Tool || !heldItem.canBeTrashed())
                        {
                            Game1.playSound("error");
                            Game1.addHUDMessage(new HUDMessage("Cannot store tools or quest items!", 3));
                            return CreateJsonResponse("error", null, "Tools or Quest Items cannot be stored.");
                        }

                        int amountTaken = Math.Min(qtyToStore, heldItem.Stack);
                        string storedId = heldItem.ItemId;
                        string storedName = heldItem.DisplayName;

                        int singleItemValue = Math.Max(0, heldItem.sellToStorePrice());
                        int totalValue = singleItemValue * amountTaken;
                        int staminaCost = Math.Max(5, totalValue / 50);

                        if (Game1.player.stamina < staminaCost)
                        {
                            Game1.playSound("cancel");
                            Game1.addHUDMessage(new HUDMessage($"Device failed to take item: Need {staminaCost} Energy.", 3));
                            return CreateJsonResponse("error", null, $"Not enough stamina. Need {staminaCost} Energy.");
                        }

                        Game1.player.stamina -= staminaCost;

                        Item visualItem = heldItem.getOne();

                        heldItem.Stack -= amountTaken;
                        if (heldItem.Stack <= 0)
                        {
                            Game1.player.removeItemFromInventory(heldItem);
                        }

                        Game1.playSound("Ship");

                        _showItemHudMessage($"Stored {amountTaken}x {storedName} into Dimensional Bag (-{staminaCost} Energy)", visualItem);

                        var responseData = new
                        {
                            id = storedId,
                            name = storedName,
                            qty = amountTaken
                        };

                        return CreateJsonResponse("ok", JsonSerializer.Serialize(responseData), $"Stored {amountTaken}x {storedName} into the Dimensional Bag.");
                    });
                }

                case "get_player_status":
                {
                    return await _executeOnMainThread(() =>
                    {
                        if (!Context.IsWorldReady)
                            return CreateJsonResponse("error", null, "Save file is not loaded yet.");

                        var playerStatus = new
                        {
                            name = Game1.player.Name,
                            money = Game1.player.Money,
                            stamina = Math.Round(Game1.player.stamina),
                            health = Game1.player.health,
                            maxHealth = Game1.player.maxHealth
                        };

                        return CreateJsonResponse("ok", JsonSerializer.Serialize(playerStatus), "Successfully retrieved current player status.");
                    });
                }

                case "rewind_time":
                {
                    string? powerStr = request.QueryString["power"];
                    if (!int.TryParse(powerStr, out int power) || power <= 0) power = 1;

                    return await _executeOnMainThread(() =>
                    {
                        if (!Context.IsWorldReady)
                            return CreateJsonResponse("error", null, "Save file is not loaded yet.");

                        if (_getHasUsedTimeRewindToday())
                        {
                            Game1.playSound("error");
                            Game1.addHUDMessage(new HUDMessage("Time Rewind is on cooldown (1x per day).", 3));
                            return CreateJsonResponse("error", null, "Skill already used today.");
                        }

                        int stepsToRewind = power;
                        bool inSkullCavern = Game1.currentLocation is StardewValley.Locations.MineShaft mineShaft && mineShaft.mineLevel > 120;

                        if (inSkullCavern)
                        {
                            stepsToRewind = Math.Max(1, stepsToRewind / 2);
                        }

                        int initialTime = Game1.timeOfDay;

                        for (int i = 0; i < stepsToRewind; i++)
                        {
                            if (Game1.timeOfDay <= 600) break;
                            Game1.timeOfDay -= 10;
                            if (Game1.timeOfDay % 100 == 90) Game1.timeOfDay -= 40;
                        }

                        int finalTime = Game1.timeOfDay;
                        int initialHours = initialTime / 100;
                        int initialMins = initialTime % 100;
                        int finalHours = finalTime / 100;
                        int finalMins = finalTime % 100;
                        int totalMinutesRewound = ((initialHours * 60) + initialMins) - ((finalHours * 60) + finalMins);

                        if (totalMinutesRewound <= 0)
                        {
                            Game1.playSound("error");
                            return CreateJsonResponse("error", null, "Time cannot be rewound past 6:00 AM.");
                        }

                        _setHasUsedTimeRewindToday(true);
                        Game1.gameTimeInterval = 0;
                        Game1.playSound("secret1");

                        string hudMessage = $"Time Rewound by {totalMinutesRewound} Minutes!";
                        if (inSkullCavern) hudMessage += " (Skull Cavern Nerf)";

                        Game1.addHUDMessage(new HUDMessage(hudMessage, 2));

                        var responseData = new { new_time = Game1.timeOfDay, minutes_rewound = totalMinutesRewound };
                        return CreateJsonResponse("ok", JsonSerializer.Serialize(responseData), "Successfully rewound time.");
                    });
                }

                case "add_stamina":
                {
                    string? staminaStr = request.QueryString["amount"];
                    if (!int.TryParse(staminaStr, out int staminaAmount) || staminaAmount <= 0)
                        staminaAmount = 50;

                    return await _executeOnMainThread(() =>
                    {
                        if (!Context.IsWorldReady)
                            return CreateJsonResponse("error", null, "Save file is not loaded yet.");

                        float newStamina = Math.Min(Game1.player.MaxStamina, Game1.player.stamina + staminaAmount);
                        Game1.player.stamina = newStamina;

                        Game1.playSound("powerup");
                        Game1.addHUDMessage(new HUDMessage($"Recovered {staminaAmount} Energy!", 1));

                        return CreateJsonResponse("ok", Game1.player.stamina.ToString(), $"Successfully added stamina. Current stamina: {Game1.player.stamina}");
                    });
                }

                case "heal":
                {
                    string? healStr = request.QueryString["amount"];
                    if (!int.TryParse(healStr, out int healAmount) || healAmount <= 0)
                        healAmount = 30;

                    return await _executeOnMainThread(() =>
                    {
                        if (!Context.IsWorldReady)
                            return CreateJsonResponse("error", null, "Save file is not loaded yet.");

                        int newHealth = Math.Min(Game1.player.maxHealth, Game1.player.health + healAmount);
                        Game1.player.health = newHealth;

                        Game1.playSound("healSound");
                        Game1.addHUDMessage(new HUDMessage($"Recovered {healAmount} Health!", 1));

                        return CreateJsonResponse("ok", Game1.player.health.ToString(), $"Successfully healed. Current health: {Game1.player.health}");
                    });
                }

                case "ping":
                {
                    string? pairedUrl = _deviceClient.GetTargetUrl();
                    return CreateJsonResponse(
                        "ok",
                        pairedUrl,
                        pairedUrl != null
                            ? "Pong! Ludic Bridge is connected and auto-paired."
                            : "Pong! Ludic Bridge is running (waiting for non-localhost device to auto-pair)."
                    );
                }

                default:
                    return CreateJsonResponse("error", null, $"Unknown action requested: {action}");
            }
        }

        public static string CreateJsonResponse(string status, string? data, string message)
        {
            var response = new { status, data, message };
            return JsonSerializer.Serialize(response);
        }
    }
}
