using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for <see cref="P4SaveBlock"/>.</summary>
    internal class P4SaveBlockTests
    {
        private const string k_Scene = "//test/Game/Assets/Main.unity";
        private const string k_Prefab = "//test/Game/Assets/Player.prefab";

        [Test]
        public void ParseEdit_ReadsAlsoOpenedBy_FromStdout()
        {
            var others = P4SaveBlock.ParseEdit(
                k_Prefab + "#4 - opened for edit\n" +
                "... " + k_Prefab + " - also opened by bob@bob-pc\n" +
                "... " + k_Prefab + " - also opened by ann@ann_laptop\r\n", "");

            Assert.AreEqual(2, others.Count);
            Assert.IsTrue(others.All(o => o.DepotFile == k_Prefab && !o.ExclusiveLock));
            Assert.AreEqual("bob", others[0].User);
            Assert.AreEqual("bob-pc", others[0].Client);
            Assert.AreEqual("ann_laptop", others[1].Client);
        }

        [Test]
        public void ParseEdit_ReadsExclusiveLock_FromStderr_WithNoHolder()
        {
            var others = P4SaveBlock.ParseEdit("", k_Scene + " - can't edit exclusive file already opened\n");

            Assert.AreEqual(1, others.Count);
            Assert.AreEqual(k_Scene, others[0].DepotFile);
            Assert.IsTrue(others[0].ExclusiveLock);
            Assert.IsNull(others[0].User);
        }

        [Test]
        public void ParseEdit_IgnoresOtherLines()
        {
            CollectionAssert.IsEmpty(P4SaveBlock.ParseEdit(
                k_Scene + "#3 - opened for edit\n" + k_Scene + " - must sync/resolve #4 before submitting\n",
                "Some file(s) could not be opened\n"));
        }

        [Test]
        public void WithoutLinesFor_RemovesOnlyTheHandledFiles()
        {
            var r = new P4Result
            {
                ExitCode = 1,
                Output = k_Prefab + "#4 - opened for edit\n... " + k_Prefab + " - also opened by bob@bob-pc",
                Errors = k_Scene + " - can't edit exclusive file already opened\n//test/Game/Assets/x.txt - other error",
            };

            var filtered = P4SaveBlock.WithoutLinesFor(r, new HashSet<string> { k_Scene, k_Prefab });

            Assert.AreEqual(1, filtered.ExitCode);
            Assert.AreEqual(k_Prefab + "#4 - opened for edit", filtered.Output);
            Assert.AreEqual("//test/Game/Assets/x.txt - other error", filtered.Errors);
            Assert.AreSame(r, P4SaveBlock.WithoutLinesFor(r, new HashSet<string>()));
        }

        [Test]
        public void Blocks_ExclusiveLocksAlways_OrdinaryCheckoutsOnlyWithAnyCheckout()
        {
            Assert.IsTrue(P4SaveBlock.Blocks(P4SaveBlockMode.ExclusiveOnly, exclusive: true));
            Assert.IsFalse(P4SaveBlock.Blocks(P4SaveBlockMode.ExclusiveOnly, exclusive: false));
            Assert.IsTrue(P4SaveBlock.Blocks(P4SaveBlockMode.AnyCheckout, exclusive: true));
            Assert.IsTrue(P4SaveBlock.Blocks(P4SaveBlockMode.AnyCheckout, exclusive: false));
            Assert.IsTrue(P4SaveBlock.Blocks((P4SaveBlockMode)2, exclusive: true), "the removed \"Never\" can't unlock a save");
        }

        [Test]
        public void DialogTitle_NamesTheLockHolder_WhenEveryFileIsLocked()
        {
            var bob = new HeldFile { AssetPath = "Assets/Main.unity", Who = "bob@bob-pc", Exclusive = true };
            var ann = new HeldFile { AssetPath = "Assets/Notes.txt", Who = "ann@ann_ws", Exclusive = false };

            Assert.AreEqual("Can't save – locked by bob@bob-pc", P4SaveBlock.DialogTitle(new[] { bob }));
            Assert.AreEqual(P4SaveBlock.k_DialogTitle, P4SaveBlock.DialogTitle(new[] { bob, ann }));
        }

        [Test]
        public void FromCache_BlocksCachedLocks_AndCheckoutsOnlyWithAnyCheckout()
        {
            var locked = P4SaveBlock.FromCache("Assets/Main.unity", P4SaveBlockMode.ExclusiveOnly, "bob@bob-pc", null);
            Assert.IsNotNull(locked);
            Assert.IsTrue(locked.Exclusive);
            Assert.AreEqual("bob@bob-pc", locked.Who);

            Assert.IsNull(P4SaveBlock.FromCache("Assets/a.txt", P4SaveBlockMode.ExclusiveOnly, null, "ann@ann_ws"));
            var opened = P4SaveBlock.FromCache("Assets/a.txt", P4SaveBlockMode.AnyCheckout, null, "ann@ann_ws");
            Assert.IsNotNull(opened);
            Assert.IsFalse(opened.Exclusive);

            Assert.IsNull(P4SaveBlock.FromCache("Assets/b.txt", P4SaveBlockMode.AnyCheckout, null, null));
        }

        [Test]
        public void DialogMessage_ListsFiles_SaysChangesAreKept_AndWarnsAboutQuitting()
        {
            var blocked = new List<HeldFile>
            {
                new HeldFile { AssetPath = "Assets/Main.unity", Who = "bob@bob-pc", Exclusive = true },
                new HeldFile { AssetPath = "Assets/Notes.txt", Who = null, Exclusive = false },
            };

            var message = P4SaveBlock.DialogMessage(blocked, fromCache: false);

            StringAssert.StartsWith("Assets/Main.unity  —  bob@bob-pc (exclusive lock)\nAssets/Notes.txt  —  someone else",
                message);
            StringAssert.Contains(P4SaveBlock.k_Advice, message);
            StringAssert.Contains(P4SaveBlock.k_QuitWarning, message);
            StringAssert.DoesNotContain(P4SaveBlock.k_CacheNote, message);
            StringAssert.EndsWith(P4SaveBlock.k_CacheNote, P4SaveBlock.DialogMessage(blocked, fromCache: true));
            Assert.AreEqual("Assets/Main.unity  —  bob@bob-pc (exclusive lock)\nAssets/Notes.txt  —  someone else",
                P4SaveBlock.CopyText(blocked));
        }

        [Test]
        public void DialogMessage_ForAPrefab_SaysToTurnOffAutoSave()
        {
            var blocked = new List<HeldFile>
            {
                new HeldFile { AssetPath = "Assets/Hero.prefab", Who = "bob@bob-pc", Exclusive = true },
            };

            var message = P4SaveBlock.DialogMessage(blocked, fromCache: false);

            StringAssert.Contains("Turn off Auto Save in Prefab Mode or exit without saving. Your changes are still in the editor.",
                message);
            StringAssert.Contains(P4SaveBlock.k_NextSteps, message);
            StringAssert.DoesNotContain(P4SaveBlock.k_Kept, message);
            StringAssert.Contains(P4SaveBlock.k_QuitWarning, message);
        }

        [Test]
        public void IsPrefab_MatchesTheExtensionOnly()
        {
            Assert.IsTrue(P4SaveBlock.IsPrefab("Assets/Hero.prefab"));
            Assert.IsTrue(P4SaveBlock.IsPrefab("Assets/Hero.PREFAB"));
            Assert.IsFalse(P4SaveBlock.IsPrefab("Assets/Hero.prefab.meta"));
            Assert.IsFalse(P4SaveBlock.IsPrefab("Assets/Main.unity"));
            Assert.IsFalse(P4SaveBlock.IsPrefab(null));
        }

        [Test]
        public void NeedsDialog_OncePerPrefab_AlwaysForOtherFiles()
        {
            var prefab = new HeldFile { AssetPath = "Assets/Hero.prefab", Who = "bob@bob-pc", Exclusive = true };
            var scene = new HeldFile { AssetPath = "Assets/Main.unity", Who = "bob@bob-pc", Exclusive = true };
            var told = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Assert.IsTrue(P4SaveBlock.NeedsDialog(new[] { prefab }, told), "first time");
            told.Add("Assets/Hero.prefab");
            Assert.IsFalse(P4SaveBlock.NeedsDialog(new[] { prefab }, told), "every later auto-save");
            Assert.IsTrue(P4SaveBlock.NeedsDialog(new[] { scene }, told), "scenes are always reported");
            told.Add("Assets/Main.unity");
            Assert.IsTrue(P4SaveBlock.NeedsDialog(new[] { scene }, told), "even if listed");
            Assert.IsTrue(P4SaveBlock.NeedsDialog(new[] { prefab, scene }, told), "a mix still shows the dialog");
        }

        [Test]
        public void DialogMessage_CapsTheList()
        {
            var blocked = Enumerable.Range(0, P4Ops.k_MaxDialogLines + 3)
                .Select(i => new HeldFile { AssetPath = $"Assets/{i}.asset", Who = "bob@bob-pc" }).ToList();

            var message = P4SaveBlock.DialogMessage(blocked, fromCache: false);

            StringAssert.Contains("… and 3 more", message);
            StringAssert.DoesNotContain($"Assets/{P4Ops.k_MaxDialogLines}.asset", message);
        }

        [Test]
        public void ConsoleLines_NameTheFileAndHolder()
        {
            var b = new HeldFile { AssetPath = "Assets/Main.unity", Who = "bob@bob-pc", Exclusive = true };

            Assert.AreEqual("[P4] Didn't save Assets/Main.unity: checked out by bob@bob-pc (exclusive lock). " +
                            "Your changes are still in the editor.", P4SaveBlock.BlockedLine(b, fromCache: false));
            StringAssert.EndsWith("(Based on cached information.)", P4SaveBlock.BlockedLine(b, fromCache: true));
            StringAssert.StartsWith("[P4] Saved Assets/Main.unity, which bob@bob-pc also has checked out.",
                P4SaveBlock.SavedAnywayLine(b));
        }
    }
}
