using Avalonia;
using BatteryNotifier.Avalonia.Services;
using BatteryNotifier.Core.Services;
using CsCheck;

namespace BatteryNotifier.Tests;

public class CardProperties
{
    [Fact]
    public void Card_StaysInsideTheScreen_AtAnyPositionSizeAndScale() =>
        Gen.Select(Gen.Int[-4000, 4000], Gen.Int[-4000, 4000], Gen.Int[1200, 6000], Gen.Int[700, 4000],
                Gen.Enum<NotificationPosition>(), Gen.Double[1, 3])
            .Sample((x, y, width, height, position, scale) =>
            {
                var area = new PixelRect(x, y, width, height);
                var size = new PixelSize((int)(356 * scale), (int)(104 * scale));
                var card = new PixelRect(NotificationDisplayService.ComputeCardPosition(area, position, size, (int)(20 * scale)), size);
                var center = card.X + card.Width / 2 - (area.X + area.Width / 2);
                var side = position switch
                {
                    NotificationPosition.TopLeft or NotificationPosition.BottomLeft => -1,
                    NotificationPosition.TopRight or NotificationPosition.BottomRight => 1,
                    _ => 0,
                };
                return area.Contains(card.TopLeft) && card.Right <= area.Right && card.Bottom <= area.Bottom
                    && (side == 0 ? Math.Abs(center) <= 1 : Math.Sign(center) == side);
            });
}
