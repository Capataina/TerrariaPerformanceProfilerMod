using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.ModLoader.Config.UI;
using Terraria.UI;
using Terraria.UI.Chat;

namespace PerformanceProfiler;

/// <summary>
/// Clickable "Open Dashboard" button rendered inside tModLoader's ModConfig screen.
/// </summary>
public sealed class OpenDashboardButtonElement : ConfigElement<bool>
{
    public override void OnBind()
    {
        base.OnBind();
        Height.Set(36f, 0f);
    }

    public override void LeftClick(UIMouseEvent evt)
    {
        base.LeftClick(evt);
        SoundEngine.PlaySound(SoundID.MenuTick);
        PerformanceProfiler.OpenDashboardInBrowser();
    }

    protected override void DrawSelf(SpriteBatch spriteBatch)
    {
        base.DrawSelf(spriteBatch);

        CalculatedStyle dims = GetDimensions();
        Rectangle buttonRect = new((int)(dims.X + dims.Width - 190), (int)(dims.Y + 4), 180, 28);
        bool hovered = buttonRect.Contains(Main.mouseX, Main.mouseY);

        Color fill = hovered ? new Color(68, 64, 60) : new Color(41, 37, 36);
        Color border = hovered ? new Color(168, 162, 158) : new Color(87, 83, 78);

        Texture2D pixel = TextureAssets.MagicPixel.Value;
        spriteBatch.Draw(pixel, buttonRect, fill);
        spriteBatch.Draw(pixel, new Rectangle(buttonRect.X, buttonRect.Y, buttonRect.Width, 1), border);
        spriteBatch.Draw(pixel, new Rectangle(buttonRect.X, buttonRect.Bottom - 1, buttonRect.Width, 1), border);
        spriteBatch.Draw(pixel, new Rectangle(buttonRect.X, buttonRect.Y, 1, buttonRect.Height), border);
        spriteBatch.Draw(pixel, new Rectangle(buttonRect.Right - 1, buttonRect.Y, 1, buttonRect.Height), border);

        string url = PerformanceProfiler.Server?.Url ?? "localhost:27277";
        string label = hovered ? $"Open ({url.Replace("http://", "")})" : "Open Dashboard (F9)";
        Vector2 size = FontAssets.MouseText.Value.MeasureString(label) * 0.8f;
        Vector2 pos = new(buttonRect.X + (buttonRect.Width - size.X) * 0.5f, buttonRect.Y + (buttonRect.Height - size.Y) * 0.5f + 2f);
        ChatManager.DrawColorCodedStringWithShadow(spriteBatch, FontAssets.MouseText.Value, label, pos, Color.White, 0f, Vector2.Zero, new Vector2(0.8f));
    }
}
