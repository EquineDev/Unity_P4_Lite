using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace P4Lite.Editor.Tests
{
    /// <summary>
    /// Tests for <see cref="P4FileListView"/>, using real mouse and keyboard events in a hidden window.
    /// </summary>
    internal class P4FileListViewTests
    {
        private ListTestWindow m_Window;
        private P4FileListView m_View;
        private List<SubmitRow> m_Rows;
        private Vector2 m_Shift; // GUI position = sent position + m_Shift
        private List<SubmitRow> m_MenuRows;
        private bool m_EmptyMenu;
        private List<SubmitRow> m_Activated;

        // Cmd on macOS, Ctrl elsewhere.
        private static EventModifiers ActionKey =>
            Application.platform == RuntimePlatform.OSXEditor ? EventModifiers.Command : EventModifiers.Control;

        private void Open(List<SubmitRow> rows)
        {
            // NUnit uses one instance for the whole class.
            m_MenuRows = null;
            m_EmptyMenu = false;
            m_Activated = null;
            m_Rows = rows;
            m_View = P4FileListView.Create(tickable: true, layoutKey: null);
            m_View.SetRows(rows);
            m_View.RowsContextClicked += r => m_MenuRows = r;
            m_View.EmptyContextClicked += () => m_EmptyMenu = true;
            m_View.RowsActivated += r => m_Activated = r;

            m_Window = ScriptableObject.CreateInstance<ListTestWindow>();
            m_Window.View = m_View;
            m_Window.position = new Rect(60f, 60f, 700f, 500f);
            m_Window.Show();
            Send(new Event { type = EventType.Layout });
            Send(new Event { type = EventType.Repaint });

            var probe = new Vector2(10f, ListTestWindow.k_Top * 0.5f); // well inside the strip
            Send(new Event { type = EventType.MouseDown, button = 0, mousePosition = probe });
            Assert.IsTrue(m_Window.StripClick.HasValue, "the test window gets events");
            m_Shift = m_Window.StripClick.Value - probe;
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Window != null)
            {
                m_Window.Close();
            }
        }

        private void Send(Event evt) => m_Window.SendEvent(evt);

        private Vector2 RowPoint(int index, float x)
        {
            var y = ListTestWindow.k_Top + m_View.multiColumnHeader.height + m_View.RowHeight * (index + 0.5f);
            return new Vector2(x, y) - m_Shift;
        }

        private void Click(int index, EventModifiers modifiers = EventModifiers.None, int clickCount = 1, float x = 200f)
        {
            var p = RowPoint(index, x);
            Send(new Event { type = EventType.MouseDown, button = 0, mousePosition = p, modifiers = modifiers, clickCount = clickCount });
            Send(new Event { type = EventType.MouseUp, button = 0, mousePosition = p, modifiers = modifiers, clickCount = clickCount });
            Send(new Event { type = EventType.Repaint });
        }

        // Clicks the Status column by default.
        private void RightClick(int index, float x = 600f)
        {
            var p = RowPoint(index, x);
            Send(new Event { type = EventType.MouseDown, button = 1, mousePosition = p });
            Send(new Event { type = EventType.MouseUp, button = 1, mousePosition = p });
            Send(new Event { type = EventType.ContextClick, button = 1, mousePosition = p });
            Send(new Event { type = EventType.Repaint });
        }

        private void Key(KeyCode key, EventModifiers modifiers = EventModifiers.None)
        {
            Send(new Event { type = EventType.KeyDown, keyCode = key, modifiers = modifiers });
            Send(new Event { type = EventType.Repaint });
        }

        // Ids at these positions. FiveRows sorted by path is A=2, B=4, C=1, D=5, E=3.
        private int[] At(params int[] indexes) => indexes.Select(i => m_View.Rows[i].Id).OrderBy(i => i).ToArray();

        private int[] Selected() => m_View.GetSelection().OrderBy(i => i).ToArray();

        private static int[] Ids(IEnumerable<SubmitRow> rows) => rows.Select(r => r.Id).OrderBy(i => i).ToArray();

        [Test]
        public void Click_CtrlClick_ShiftClick()
        {
            Open(SubmitListTests.FiveRows());

            Click(1);
            CollectionAssert.AreEqual(At(1), Selected());

            Click(3, ActionKey);
            CollectionAssert.AreEqual(At(1, 3), Selected(), "Ctrl/Cmd+click adds");

            Click(1, ActionKey);
            CollectionAssert.AreEqual(At(3), Selected(), "Ctrl/Cmd+click on a selected row removes it");

            Click(0);
            Click(2, EventModifiers.Shift);
            CollectionAssert.AreEqual(At(0, 1, 2), Selected(), "Shift+click selects the range");

            Click(4);
            CollectionAssert.AreEqual(At(4), Selected(), "a plain click selects only that row");
        }

        [Test]
        public void ArrowKeys_MoveTheSelection_AndSelectAllSelectsEverything()
        {
            Open(SubmitListTests.FiveRows());
            Click(0);

            Key(KeyCode.DownArrow);
            CollectionAssert.AreEqual(At(1), Selected());

            Key(KeyCode.DownArrow, EventModifiers.Shift);
            CollectionAssert.AreEqual(At(1, 2), Selected(), "Shift+Down extends");

            Key(KeyCode.UpArrow);
            CollectionAssert.AreEqual(At(1), Selected());

            // Ctrl/Cmd+A arrives as a command.
            Send(new Event { type = EventType.ValidateCommand, commandName = "SelectAll" });
            Send(new Event { type = EventType.ExecuteCommand, commandName = "SelectAll" });
            CollectionAssert.AreEqual(At(0, 1, 2, 3, 4), Selected());
        }

        [Test]
        public void Space_TogglesTheSelectedRowsTicks()
        {
            Open(SubmitListTests.FiveRows()); // C (1) and E (3) are ticked
            Click(0);
            Click(2, ActionKey); // A isn't ticked, C is

            Key(KeyCode.Space);
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, Ids(m_Rows.Where(r => r.Ticked)), "any unticked → tick the selected");

            Key(KeyCode.Space);
            CollectionAssert.AreEqual(new[] { 3 }, Ids(m_Rows.Where(r => r.Ticked)), "all ticked → untick the selected");
            CollectionAssert.AreEqual(At(0, 2), Selected(), "Space doesn't change the selection");
        }

        [Test]
        public void RightClick_OnAnUnselectedRow_SelectsOnlyIt()
        {
            Open(SubmitListTests.FiveRows());
            Click(0);
            Click(1, ActionKey);

            RightClick(3);

            CollectionAssert.AreEqual(At(3), Ids(m_MenuRows));
            CollectionAssert.AreEqual(At(3), Selected());
            Assert.IsFalse(m_EmptyMenu);
        }

        [Test]
        public void RightClick_OnASelectedGroup_ActsOnAllOfIt()
        {
            Open(SubmitListTests.FiveRows());
            Click(0);
            Click(2, EventModifiers.Shift);

            RightClick(1);

            CollectionAssert.AreEqual(At(0, 1, 2), Ids(m_MenuRows));
            CollectionAssert.AreEqual(At(0, 1, 2), Selected(), "the selection is unchanged");
        }

        [Test]
        public void RightClick_OnEmptySpace_OpensTheListMenu()
        {
            Open(SubmitListTests.FiveRows());

            RightClick(10, x: 200f);

            Assert.IsTrue(m_EmptyMenu);
            Assert.IsNull(m_MenuRows);
        }

        [Test]
        public void DoubleClick_AndEnter_ShowTheRows()
        {
            Open(SubmitListTests.FiveRows());

            Click(2);
            Click(2, clickCount: 2);
            CollectionAssert.AreEqual(At(2), Ids(m_Activated), "double-click shows that row");

            m_Activated = null;
            Click(0);
            Click(1, ActionKey);
            Key(KeyCode.Return);
            CollectionAssert.AreEqual(At(0, 1), Ids(m_Activated), "Enter shows the selected rows");
        }

        [Test]
        public void ClickingAColumnHeader_SortsByIt()
        {
            Open(SubmitListTests.FiveRows());
            var p = new Vector2(30f + 40f, ListTestWindow.k_Top + m_View.multiColumnHeader.height * 0.5f) - m_Shift; // Action

            Send(new Event { type = EventType.MouseDown, button = 0, mousePosition = p, clickCount = 1 });
            Send(new Event { type = EventType.MouseUp, button = 0, mousePosition = p, clickCount = 1 });

            Assert.AreEqual(1, m_View.multiColumnHeader.sortedColumnIndex, "the Action column");
            var expected = SubmitListTests.FiveRows();
            SubmitList.Sort(expected, SubmitColumn.Action, m_View.multiColumnHeader.IsSortedAscending(1));
            CollectionAssert.AreEqual(expected.Select(r => r.Id), m_View.Rows.Select(r => r.Id));
        }

        [Test]
        public void FiveThousandRows_ScrollSmoothly()
        {
            Open(Enumerable.Range(1, 5000)
                .Select(i => SubmitListTests.Row(i, $"Assets/Folder{i % 37}/File{i:D5}.prefab", i % 3 == 0 ? "add" : "edit",
                    ticked: i % 2 == 0, status: i % 50 == 0 ? "local-only" : ""))
                .ToList());
            var inside = RowPoint(5, 200f);

            const int frames = 60;
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < frames; i++)
            {
                Send(new Event { type = EventType.ScrollWheel, mousePosition = inside, delta = new Vector2(0f, 20f) });
                Send(new Event { type = EventType.Layout });
                Send(new Event { type = EventType.Repaint });
            }
            clock.Stop();

            Assert.Greater(m_View.state.scrollPos.y, 0f, "the list scrolled");
            var perFrame = clock.Elapsed.TotalMilliseconds / frames;
            TestContext.WriteLine($"5,000 rows: {perFrame:F2} ms per scroll + repaint");
            Assert.Less(perFrame, 16.0, "under one 60 fps frame");
        }
    }
}
