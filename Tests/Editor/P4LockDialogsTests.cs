using System.Collections.Generic;
using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for <see cref="P4LockDialogs"/>.</summary>
    internal class P4LockDialogsTests
    {
        private static readonly HeldFile s_Bob = new HeldFile { AssetPath = "Assets/Main.unity", Who = "bob@bob-pc", Exclusive = true };
        private static readonly HeldFile s_Ann = new HeldFile { AssetPath = "Assets/Hero.prefab", Who = "ann@ann_ws", Exclusive = true };

        private static string Depot(string asset) => "//test/Game/" + asset;

        private static OtherOpen Lock(string depot) =>
            new OtherOpen { DepotFile = depot, User = "bob", Client = "bob-pc", ExclusiveLock = true };

        [Test]
        public void Title_NamesTheHolder_OnlyWhenThereIsOne()
        {
            Assert.AreEqual("Can't check out – locked by bob@bob-pc", P4LockDialogs.Title("check out", new[] { s_Bob }));
            Assert.AreEqual("Can't check out – locked by someone else", P4LockDialogs.Title("check out", new[] { s_Bob, s_Ann }));
            Assert.AreEqual("Can't move – locked by someone else",
                P4LockDialogs.Title("move", new[] { new HeldFile { AssetPath = "Assets/a", Who = null } }));
        }

        [Test]
        public void CheckOutMessage_SaysWhoHasThem_AndWhetherTheRestAreCheckedOut()
        {
            var alone = P4LockDialogs.CheckOutMessage(new[] { s_Bob }, 0);
            StringAssert.StartsWith("Assets/Main.unity  —  bob@bob-pc", alone);
            StringAssert.DoesNotContain("being checked out", alone);

            StringAssert.EndsWith("The other 2 items you selected are being checked out.",
                P4LockDialogs.CheckOutMessage(new[] { s_Bob }, 2));
            StringAssert.EndsWith("The other item you selected is being checked out.",
                P4LockDialogs.CheckOutMessage(new[] { s_Bob }, 1));
        }

        [Test]
        public void LockedSection_SaysTheButtonsOnlyCoverTheOthers()
        {
            var text = P4LockDialogs.LockedSection(new[] { s_Bob }, 3);

            StringAssert.Contains("won't be checked out", text);
            StringAssert.Contains("Assets/Main.unity  —  bob@bob-pc", text);
            StringAssert.EndsWith("The buttons below apply only to the other 3 items you selected.", text);
        }

        [Test]
        public void MoveDeleteMessage_SaysNothingHappened()
        {
            StringAssert.Contains("Nothing was moved.", P4LockDialogs.MoveDeleteMessage("move", "Assets/Main.unity", new[] { s_Bob }));
            StringAssert.StartsWith("Assets/Levels can't be deleted",
                P4LockDialogs.MoveDeleteMessage("delete", "Assets/Levels", new[] { s_Bob, s_Ann }));
            Assert.AreEqual("[P4] Didn't delete Assets/Levels: locked by bob@bob-pc, ann@ann_ws.",
                P4LockDialogs.MoveDeleteLine("delete", "Assets/Levels", new[] { s_Bob, s_Ann }));
            Assert.AreEqual("[P4] Didn't check out Assets/Main.unity: locked by bob@bob-pc.", P4LockDialogs.CheckOutLine(s_Bob));
        }

        [Test]
        public void LockedAssets_LeavesOutLockedFilesAndMeta_KeepsFoldersAndUnlockedFiles()
        {
            var others = new List<OtherOpen>
            {
                Lock(Depot("Assets/Main.unity")),
                Lock(Depot("Assets/Hero.prefab.meta")),
                new OtherOpen { DepotFile = Depot("Assets/Notes.txt"), User = "ann", Client = "ann_ws" },
                Lock(Depot("Assets/Levels/L1.unity")),
            };
            var assets = new[] { "Assets/Main.unity", "Assets/Hero.prefab", "Assets/Notes.txt", "Assets/Levels", "Assets/Free.mat" };

            var left = P4LockDialogs.LockedAssets(assets, Depot, a => a == "Assets/Levels", others);

            CollectionAssert.AreEquivalent(new[] { "Assets/Main.unity", "Assets/Hero.prefab" }, left);
        }

        [Test]
        public void LockedAssets_UnknownDepotLocation_LeavesOutEveryFile_OnlyIfSomethingIsLocked()
        {
            var assets = new[] { "Assets/a.asset", "Assets/Folder" };

            CollectionAssert.AreEquivalent(new[] { "Assets/a.asset" },
                P4LockDialogs.LockedAssets(assets, _ => null, a => a == "Assets/Folder", new[] { Lock("//x/y.unity") }));
            CollectionAssert.IsEmpty(P4LockDialogs.LockedAssets(assets, _ => null, _ => false,
                new[] { new OtherOpen { DepotFile = "//x/y.unity", User = "ann", Client = "ann_ws" } }));
        }

        [Test]
        public void Unconfirmed_SaysWhatIsUnknown_AndNamesTheButtonByVerb()
        {
            var text = P4LockDialogs.UnconfirmedMessage("move", "Assets/Main.unity");

            StringAssert.Contains("couldn't confirm that no one else has Assets/Main.unity locked", text);
            StringAssert.Contains("Perforce won't record the move", text);
            StringAssert.EndsWith("Your answer applies to everything in this move.", text);
            Assert.AreEqual("Move Locally Anyway", P4LockDialogs.UnconfirmedButton("move"));
            Assert.AreEqual("Delete Locally Anyway", P4LockDialogs.UnconfirmedButton("delete"));
        }
    }
}
