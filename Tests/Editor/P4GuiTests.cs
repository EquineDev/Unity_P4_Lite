using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for the tooltip cache in <see cref="P4Gui"/>.</summary>
    internal class P4GuiTests
    {
        [Test]
        public void TooltipContent_IsReusedForTheSameStateAndDetail()
        {
            var first = P4Gui.TooltipContent(P4BadgeKind.LockedByOther, "bob@bob_ws");

            Assert.AreSame(first, P4Gui.TooltipContent(P4BadgeKind.LockedByOther, "bob@bob_ws"));
            Assert.AreNotSame(first, P4Gui.TooltipContent(P4BadgeKind.LockedByOther, "amy@amy_ws"));
            Assert.AreNotSame(first, P4Gui.TooltipContent(P4BadgeKind.Other, "bob@bob_ws"));
        }

        [Test]
        public void TooltipContent_HasNoTextAndTheLegendTooltip()
        {
            var content = P4Gui.TooltipContent(P4BadgeKind.Other, "integrate");

            Assert.AreEqual(string.Empty, content.text);
            Assert.AreEqual(P4Colors.Tooltip(P4BadgeKind.Other, "integrate"), content.tooltip);
            Assert.AreEqual(P4Colors.Label(P4BadgeKind.Edit), P4Gui.TooltipContent(P4BadgeKind.Edit, null).tooltip);
        }

        [Test]
        public void TooltipContent_StaysCorrectPastTheCap()
        {
            for (int i = 0; i <= P4Gui.k_MaxCachedTooltips; i++)
            {
                Assert.AreEqual($"Exclusively locked by user{i}@ws",
                    P4Gui.TooltipContent(P4BadgeKind.LockedByOther, $"user{i}@ws").tooltip);
            }
        }
    }
}
