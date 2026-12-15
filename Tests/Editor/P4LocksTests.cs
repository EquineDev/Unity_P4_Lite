using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for the parsing in <see cref="P4Locks"/>.</summary>
    internal class P4LocksTests
    {
        [Test]
        public void Parse_MapsDepotFileToUserAtWorkspace_LeavingOutOwnLocks()
        {
            var output =
                "... depotFile //test/Game/Assets/Main.unity\n... client bob_ws\n... user bob\n\n" +
                "... depotFile //test/Game/Assets/Mine.prefab\n... client My_WS\n... user me\n\n";

            var map = P4Locks.Parse(output, "my_ws");

            Assert.AreEqual(1, map.Count);
            Assert.AreEqual("bob@bob_ws", map["//test/Game/Assets/Main.unity"]);
            Assert.IsTrue(map.ContainsKey("//TEST/Game/Assets/Main.unity"), "depot path lookups should ignore case");
        }

        [Test]
        public void ParseAll_SplitsLocksFromAllCheckouts_JoiningSeveralWorkspaces()
        {
            var output =
                "... depotFile //test/Game/Assets/Main.unity\n... client bob_ws\n... user bob\n... type binary+l\n\n" +
                "... depotFile //test/Game/Assets/Notes.txt\n... client ann_ws\n... user ann\n... type text\n\n" +
                "... depotFile //test/Game/Assets/Notes.txt\n... client cat_ws\n... user cat\n... type text\n\n" +
                "... depotFile //test/Game/Assets/Mine.prefab\n... client my_ws\n... user me\n... type text\n\n";

            P4Locks.ParseAll(output, "MY_WS", out var locks, out var others);

            Assert.AreEqual(1, locks.Count);
            Assert.AreEqual("bob@bob_ws", locks["//test/Game/Assets/Main.unity"]);
            Assert.AreEqual(2, others.Count, "our own checkout is left out");
            Assert.AreEqual("bob@bob_ws", others["//test/Game/Assets/Main.unity"]);
            Assert.AreEqual("ann@ann_ws, cat@cat_ws", others["//test/Game/Assets/notes.txt"]);
        }
    }
}
