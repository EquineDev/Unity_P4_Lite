using System;
using System.Linq;
using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for <see cref="P4Colors"/>.</summary>
    internal class P4ColorsTests
    {
        [Test]
        public void Legend_ListsEveryBadgeStateOnce()
        {
            var all = Enum.GetValues(typeof(P4BadgeKind)).Cast<P4BadgeKind>().ToList();

            CollectionAssert.AreEquivalent(all, P4Colors.All);
            CollectionAssert.AllItemsAreUnique(P4Colors.All);
        }

        [Test]
        public void EveryState_HasItsOwnColourAndLabel()
        {
            var colours = P4Colors.All.Select(P4Colors.For).ToList();
            var labels = P4Colors.All.Select(P4Colors.Label).ToList();

            CollectionAssert.AllItemsAreUnique(colours, "two badge states share a colour");
            CollectionAssert.AllItemsAreUnique(labels);
            Assert.IsTrue(labels.All(l => !string.IsNullOrWhiteSpace(l)));
        }

        [TestCase("edit", P4BadgeKind.Edit)]
        [TestCase("add", P4BadgeKind.Add)]
        [TestCase("move/add", P4BadgeKind.Move)]
        [TestCase("delete", P4BadgeKind.Delete)]
        [TestCase("move/delete", P4BadgeKind.Delete)]
        [TestCase("integrate", P4BadgeKind.Other)]
        [TestCase("branch", P4BadgeKind.Other)]
        public void KindForAction(string action, P4BadgeKind expected)
        {
            Assert.AreEqual(expected, P4Colors.KindForAction(action));
        }

        [Test]
        public void Tooltip_MatchesTheLegend_AndNamesTheLockHolder()
        {
            Assert.AreEqual(P4Colors.Label(P4BadgeKind.Edit), P4Colors.Tooltip(P4BadgeKind.Edit, "edit"));
            Assert.AreEqual("Exclusively locked by bob@bob_ws", P4Colors.Tooltip(P4BadgeKind.LockedByOther, "bob@bob_ws"));
            Assert.AreEqual("Other pending action (integrate)", P4Colors.Tooltip(P4BadgeKind.Other, "integrate"));
            StringAssert.StartsWith("Exclusively locked by", P4Colors.Label(P4BadgeKind.LockedByOther));
        }

        [Test]
        public void Tooltip_WithoutDetail_IsTheLegendText()
        {
            foreach (var kind in P4Colors.All)
            {
                Assert.AreEqual(P4Colors.Label(kind), P4Colors.Tooltip(kind, null));
            }
        }
    }
}
