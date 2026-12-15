using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace P4Lite.Editor.Tests
{
    /// <summary>
    /// Tests for <see cref="SubmitList"/> and the parts of <see cref="P4FileListView"/> that don't need a window.
    /// </summary>
    internal class SubmitListTests
    {
        internal static SubmitRow Row(int id, string path, string action = "edit", bool ticked = false, string status = "",
            string change = "default")
        {
            return new SubmitRow
            {
                Id = id,
                Ticked = ticked,
                Status = status,
                File = new OpenedFile { AssetPath = path, Action = action, Change = change, DepotFile = "//d/" + path },
            };
        }

        internal static List<SubmitRow> FiveRows() => new List<SubmitRow>
        {
            Row(1, "Assets/C.prefab", "edit", ticked: true),
            Row(2, "Assets/A.unity", "add", status: "local-only"),
            Row(3, "Assets/E.mat", "delete", ticked: true, status: "locked by bob@bob-pc"),
            Row(4, "Assets/B.png", "move/add"),
            Row(5, "Assets/D.asset", "edit"),
        };

        private static P4FileListView View(List<SubmitRow> rows, bool tickable = true)
        {
            var view = P4FileListView.Create(tickable, layoutKey: null);
            view.SetRows(rows);
            return view;
        }

        private static List<int> Ids(IEnumerable<SubmitRow> rows) => rows.Select(r => r.Id).ToList();

        private static List<int> Selection(P4FileListView view) => view.GetSelection().OrderBy(i => i).ToList();

        [Test]
        public void Status_SaysLockedNewerAndLocalOnly()
        {
            Assert.AreEqual("", SubmitList.Status(false, null, null, "4", "4"));
            Assert.AreEqual("locked by bob@bob-pc", SubmitList.Status(false, "bob@bob-pc", "ann@ws", null, null));
            Assert.AreEqual("also checked out by ann@ws", SubmitList.Status(false, null, "ann@ws", null, null));
            Assert.AreEqual("newer version on server (#5, you have #3); local-only", SubmitList.Status(true, null, null, "3", "5"));
            Assert.AreEqual("", SubmitList.Status(false, null, null, null, "5"), "a new file has no revision to be behind");
        }

        [Test]
        public void RightClick_OnAnUnselectedRow_SelectsOnlyIt()
        {
            var view = View(FiveRows());
            view.SetSelection(new List<int> { 1, 2 });

            var rows = view.PrepareContextMenu(3);

            CollectionAssert.AreEqual(new[] { 3 }, Ids(rows));
            CollectionAssert.AreEqual(new[] { 3 }, Selection(view));
        }

        [Test]
        public void RightClick_OnASelectedGroup_ActsOnAllOfIt()
        {
            var view = View(FiveRows());
            view.SetSelection(new List<int> { 1, 2, 5 });

            var rows = view.PrepareContextMenu(5);

            CollectionAssert.AreEquivalent(new[] { 1, 2, 5 }, Ids(rows));
            CollectionAssert.AreEqual(new[] { 1, 2, 5 }, Selection(view), "the selection is unchanged");

            CollectionAssert.AreEqual(new[] { 7 }, SubmitList.MenuTargets(7, new List<int> { 1 }, out bool reselect));
            Assert.IsTrue(reselect);
        }

        [Test]
        public void Space_TogglesTheSelectedRowsTicks_AndLeavesTheRest()
        {
            var rows = FiveRows();
            var view = View(rows);
            int changes = 0;
            view.TicksChanged += () => changes++;
            view.SetSelection(new List<int> { 1, 2 }); // 1 is ticked, 2 isn't

            view.ToggleSelectedTicks();
            Assert.IsTrue(rows.Single(r => r.Id == 1).Ticked && rows.Single(r => r.Id == 2).Ticked, "any unticked → tick all");

            view.ToggleSelectedTicks();
            Assert.IsFalse(rows.Single(r => r.Id == 1).Ticked || rows.Single(r => r.Id == 2).Ticked, "all ticked → untick all");

            Assert.IsTrue(rows.Single(r => r.Id == 3).Ticked, "an unselected row keeps its tick");
            Assert.AreEqual(2, changes);

            view.SetSelection(new List<int>());
            view.ToggleSelectedTicks();
            Assert.AreEqual(2, changes, "nothing selected, nothing toggled");
        }

        [TestCase(SubmitColumn.File, true, new[] { 2, 4, 1, 5, 3 })]
        [TestCase(SubmitColumn.File, false, new[] { 3, 5, 1, 4, 2 })]
        [TestCase(SubmitColumn.Tick, true, new[] { 1, 3, 2, 4, 5 })]
        [TestCase(SubmitColumn.Tick, false, new[] { 2, 4, 5, 1, 3 })]
        [TestCase(SubmitColumn.Action, true, new[] { 2, 3, 1, 5, 4 })]
        [TestCase(SubmitColumn.Action, false, new[] { 4, 1, 5, 3, 2 })]
        [TestCase(SubmitColumn.Status, true, new[] { 4, 1, 5, 2, 3 })]
        [TestCase(SubmitColumn.Status, false, new[] { 3, 2, 4, 1, 5 })]
        // Ties stay in path order when descending.
        public void SortByEachColumn_ReordersTheList(SubmitColumn column, bool ascending, int[] expected)
        {
            var view = View(FiveRows());

            view.SortBy(column, ascending);

            CollectionAssert.AreEqual(expected, Ids(view.Rows));
            CollectionAssert.AreEqual(expected, view.GetRows().Select(i => i.id).ToList(), "the drawn rows follow");
        }

        [Test]
        public void SortByChangelist_IsNumeric()
        {
            var rows = new List<SubmitRow>
            {
                Row(1, "Assets/A.prefab", change: "120"),
                Row(2, "Assets/B.prefab", change: "9"),
                Row(3, "Assets/C.prefab", change: "1000"),
            };
            var view = View(rows, tickable: false);

            view.SortBy(SubmitColumn.Changelist, true);

            CollectionAssert.AreEqual(new[] { 2, 1, 3 }, Ids(view.Rows));
        }

        [Test]
        public void SelectionAndTicks_SurviveARefresh()
        {
            var view = View(FiveRows());
            view.SetSelection(new List<int> { 1, 3 });

            var fewer = FiveRows().Where(r => r.Id != 3).ToList();
            view.SetRows(fewer);

            CollectionAssert.AreEqual(new[] { 1 }, Selection(view), "a row that's gone is no longer selected");
        }

        [Test]
        public void FiveThousandRows_BuildAndSortQuickly()
        {
            var rows = Enumerable.Range(1, 5000)
                .Select(i => Row(i, $"Assets/Folder{i % 37}/File{i:D5}.prefab", i % 3 == 0 ? "add" : "edit", ticked: i % 2 == 0,
                    status: i % 50 == 0 ? "local-only" : ""))
                .ToList();
            var view = P4FileListView.Create(tickable: true, layoutKey: null);

            var clock = Stopwatch.StartNew();
            view.SetRows(rows);
            foreach (SubmitColumn column in new[] { SubmitColumn.Tick, SubmitColumn.Action, SubmitColumn.File, SubmitColumn.Status })
            {
                view.SortBy(column, false);
            }
            clock.Stop();

            Assert.AreEqual(5000, view.GetRows().Count);
            Assert.Less(clock.ElapsedMilliseconds, 1000, "one refresh plus four sorts of 5,000 rows");
            view.SetSelection(Enumerable.Range(1, 5000).ToList());
            Assert.AreEqual(5000, view.SelectedRows().Count);
        }

        [Test]
        public void Layout_RoundTripsThroughJson()
        {
            var json = JsonUtility.ToJson(new ListLayout { Widths = new[] { 30f, 95f, 320f }, SortColumn = 2, Ascending = false });
            var back = new ListLayout();
            JsonUtility.FromJsonOverwrite(json, back);

            CollectionAssert.AreEqual(new[] { 30f, 95f, 320f }, back.Widths);
            Assert.AreEqual(2, back.SortColumn);
            Assert.IsFalse(back.Ascending);
        }
    }
}
