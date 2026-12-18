using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for the tooltip cache in <see cref="P4Gui"/>.</summary>
    internal class P4GuiTests
    {
        private bool m_OldAlwaysCheck;

        // With the option on there's no out-of-date note, so the tooltips below are the legend's alone.
        [SetUp]
        public void SetUp()
        {
            m_OldAlwaysCheck = P4Settings.AlwaysCheckServer;
            P4Settings.AlwaysCheckServer = true;
        }

        [TearDown]
        public void TearDown()
        {
            P4Settings.AlwaysCheckServer = m_OldAlwaysCheck;
        }

        [Test]
        public void TooltipContent_AddsTheOutOfDateNote_OnlyWhileAlwaysCheckServerIsOff()
        {
            var legend = P4Colors.Tooltip(P4BadgeKind.Edit, null);
            Assert.AreEqual(legend, P4Gui.TooltipContent(P4BadgeKind.Edit, null).tooltip);

            P4Settings.AlwaysCheckServer = false;
            Assert.AreEqual(legend + "\n" + LiveCheck.TooltipNote(P4Settings.PeriodicRefreshSeconds),
                P4Gui.TooltipContent(P4BadgeKind.Edit, null).tooltip);

            P4Settings.AlwaysCheckServer = true;
            Assert.AreEqual(legend, P4Gui.TooltipContent(P4BadgeKind.Edit, null).tooltip);
        }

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
