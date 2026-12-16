using System;
using LudicBridgeStardew.Services;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;

namespace LudicBridgeStardew.UI
{
    /// <summary>
    /// Renders the Dimensional Bag button in the Inventory menu and handles drag-and-drop item transfers.
    /// </summary>
    public class DimensionalBagOverlay
    {
        private readonly IModHelper _helper;
        private readonly ExternalDeviceClient _deviceClient;
        private readonly Action<string, Item> _showItemHudMessage;

        private Rectangle _bagButtonRect;
        private bool _isHoveringBag;

        public DimensionalBagOverlay(
            IModHelper helper,
            ExternalDeviceClient deviceClient,
            Action<string, Item> showItemHudMessage)
        {
            _helper = helper;
            _deviceClient = deviceClient;
            _showItemHudMessage = showItemHudMessage;
        }

        /// <summary>
        /// Draws the Dimensional Bag icon under the cursor and held item, on the same layer as built-in inventory buttons.
        /// </summary>
        public void OnRenderingActiveMenu(object? sender, RenderingActiveMenuEventArgs e)
        {
            if (Game1.activeClickableMenu is GameMenu gameMenu && gameMenu.currentTab == GameMenu.inventoryTab)
            {
                if (gameMenu.pages[GameMenu.inventoryTab] is not InventoryPage invPage)
                    return;

                int xPos = invPage.xPositionOnScreen + invPage.width + 4;
                int yPos = invPage.yPositionOnScreen + 300;

                _bagButtonRect = new Rectangle(xPos, yPos, 64, 64);
                int mouseX = Game1.getMouseX();
                int mouseY = Game1.getMouseY();
                _isHoveringBag = _bagButtonRect.Contains(mouseX, mouseY);

                float scale = _isHoveringBag ? 4.5f : 4.0f;
                int offset = _isHoveringBag ? -4 : 0;

                var bagData = ItemRegistry.GetData("(O)275");
                if (bagData != null)
                {
                    e.SpriteBatch.Draw(
                        bagData.GetTexture(),
                        new Vector2(_bagButtonRect.X + offset, _bagButtonRect.Y + offset),
                        bagData.GetSourceRect(),
                        Color.White,
                        0f,
                        Vector2.Zero,
                        scale,
                        SpriteEffects.None,
                        1f
                    );
                }
            }
        }

        /// <summary>
        /// Draws the custom hover tooltip on top of the active inventory menu.
        /// </summary>
        public void OnRenderedActiveMenu(object? sender, RenderedActiveMenuEventArgs e)
        {
            if (Game1.activeClickableMenu is GameMenu gameMenu && gameMenu.currentTab == GameMenu.inventoryTab)
            {
                if (_isHoveringBag)
                {
                    string tooltipText = _deviceClient.IsPaired()
                        ? "Dimensional Bag\nDrop items here to send to device."
                        : "Dimensional Bag\nNot paired yet. Send a request from your device first.";

                    IClickableMenu.drawHoverText(e.SpriteBatch, tooltipText, Game1.smallFont);
                }
            }
        }

        /// <summary>
        /// Handles dropping an item onto the Dimensional Bag icon, applying stamina cost and sending it to the paired device.
        /// </summary>
        public void OnInventoryDropClicked(object? sender, ButtonPressedEventArgs e)
        {
            if (e.Button != SButton.MouseLeft) return;

            if (Game1.activeClickableMenu is GameMenu gameMenu && gameMenu.currentTab == GameMenu.inventoryTab)
            {
                int mouseX = (int)e.Cursor.ScreenPixels.X;
                int mouseY = (int)e.Cursor.ScreenPixels.Y;

                if (_bagButtonRect.Contains(mouseX, mouseY))
                {
                    Item? cursorItem = Game1.player.CursorSlotItem;
                    if (cursorItem == null) return;

                    if (!_deviceClient.IsPaired())
                    {
                        Game1.playSound("cancel");
                        Game1.addHUDMessage(new HUDMessage("Device not paired yet! Send a request from your device first.", 3));
                        _helper.Input.Suppress(e.Button);
                        return;
                    }

                    if (cursorItem is StardewValley.Tool || !cursorItem.canBeTrashed())
                    {
                        Game1.playSound("error");
                        return;
                    }

                    int qtyToSend = cursorItem.Stack;
                    string itemName = cursorItem.DisplayName;

                    // Stamina cost scales with total item sell value (minimum 10 Energy).
                    int singleItemValue = Math.Max(0, cursorItem.sellToStorePrice());
                    int totalValue = singleItemValue * qtyToSend;
                    int staminaCost = Math.Max(10, totalValue / 50);

                    if (Game1.player.stamina < staminaCost)
                    {
                        Game1.playSound("cancel");
                        Game1.addHUDMessage(new HUDMessage($"Not enough stamina! Need {staminaCost} Energy.", 3));
                        _helper.Input.Suppress(e.Button);
                        return;
                    }

                    Game1.player.stamina -= staminaCost;
                    Game1.playSound("Ship");
                    Game1.player.CursorSlotItem = null;

                    _showItemHudMessage($"Sent {qtyToSend}x {itemName} (-{staminaCost} Energy)", cursorItem);
                    _deviceClient.SendItemFromInventory(cursorItem);

                    _helper.Input.Suppress(e.Button);
                }
            }
        }
    }
}
