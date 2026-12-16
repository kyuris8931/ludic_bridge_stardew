using System;
using LudicBridgeStardew.Models;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;

namespace LudicBridgeStardew.UI
{
    /// <summary>
    /// Displays remaining Play Tickets on the Title Screen and locks New/Load/Co-op when no tickets remain.
    /// </summary>
    public class TitleScreenOverlay
    {
        private readonly IModHelper _helper;
        private readonly Func<GlobalModData> _getGlobalData;
        private int _originalExitX = -1;

        public TitleScreenOverlay(IModHelper helper, Func<GlobalModData> getGlobalData)
        {
            _helper = helper;
            _getGlobalData = getGlobalData;
        }

        public void OnRenderedActiveMenu(object? sender, RenderedActiveMenuEventArgs e)
        {
            if (Game1.activeClickableMenu is not TitleMenu titleMenu)
                return;

            bool isTransitioning = _helper.Reflection
                .GetField<bool>(titleMenu, "isTransitioningButtons", false)?
                .GetValue() ?? false;

            if (TitleMenu.subMenu != null || titleMenu.buttons.Count == 0 || !titleMenu.titleInPosition || isTransitioning)
                return;

            GlobalModData data = _getGlobalData();
            ClickableTextureComponent? exitBtn = null;

            foreach (var btn in titleMenu.buttons)
            {
                if (btn.name == "Exit")
                    exitBtn = btn;
            }

            string mainText;
            if (data.PlayTickets <= 0)
            {
                mainText = "Spend your precious Play Tickets from your hard-earned day!";
                foreach (var btn in titleMenu.buttons)
                {
                    if (btn.name is "New" or "Load" or "Co-op")
                    {
                        btn.visible = false;
                    }
                    else if (btn.name == "Exit")
                    {
                        if (_originalExitX == -1) _originalExitX = btn.bounds.X;
                        btn.bounds.X = (Game1.uiViewport.Width / 2) - (btn.bounds.Width / 2);
                    }
                }
            }
            else
            {
                mainText = $"Please enjoy every minute of this game. ({data.PlayTickets} Day Passes Remaining)";
                foreach (var btn in titleMenu.buttons)
                {
                    btn.visible = true;
                    if (btn.name == "Exit" && _originalExitX != -1)
                    {
                        btn.bounds.X = _originalExitX;
                        _originalExitX = -1;
                    }
                }
            }

            SpriteFont fontToUse = Game1.smallFont;
            Vector2 textSize = fontToUse.MeasureString(mainText);
            int textY;

            if (data.PlayTickets <= 0 && exitBtn != null)
            {
                textY = exitBtn.bounds.Y - (int)textSize.Y - 30;
            }
            else
            {
                int minY = Game1.uiViewport.Height;
                foreach (var btn in titleMenu.buttons)
                {
                    if (btn.bounds.Y < minY) minY = btn.bounds.Y;
                }
                textY = minY - (int)textSize.Y - 30;
            }

            Vector2 textPos = new Vector2((Game1.uiViewport.Width / 2) - (textSize.X / 2), textY);
            titleMenu.drawMouse(e.SpriteBatch);
            Utility.drawTextWithShadow(e.SpriteBatch, mainText, fontToUse, textPos, Color.White, 1f, -1f, -1, -1, 0.7f);
        }
    }
}
