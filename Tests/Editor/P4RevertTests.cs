using System.Collections.Generic;
using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for <see cref="P4Revert"/>.</summary>
    internal class P4RevertTests
    {
        private static OpenedFile File(string asset, string action, string depot = null, string moved = null) =>
            new OpenedFile { AssetPath = asset, Action = action, DepotFile = depot, MovedFile = moved, Change = "default" };

        private static RevertTarget Target(string asset, string action, string other = null) =>
            new RevertTarget { AssetPath = asset, Action = action, OtherPath = other };

        [Test]
        public void Targets_TreatAssetAndMetaAsOneFile()
        {
            var rows = new[] { File("Assets/A.prefab.meta", "edit"), File("Assets/A.prefab", "edit") };

            var targets = P4Revert.Targets(rows, rows);

            Assert.AreEqual(1, targets.Count);
            Assert.AreEqual("Assets/A.prefab", targets[0].AssetPath);
            CollectionAssert.AreEqual(new[] { "Assets/A.prefab" }, P4Revert.PathsToRevert(targets),
                "P4.Specs adds the .meta, so only the asset is passed");
        }

        [Test]
        public void Targets_UseTheAssetsActionOverItsMetas()
        {
            var rows = new[] { File("Assets/B.png.meta", "edit"), File("Assets/B.png", "add") };

            Assert.AreEqual("add", P4Revert.Targets(rows, rows)[0].Action);
        }

        [Test]
        public void Targets_IncludeTheOtherHalfOfAMove()
        {
            var moveAdd = File("Assets/New/C.mat", "move/add", "//d/Assets/New/C.mat", "//d/Assets/Old/C.mat");
            var moveDelete = File("Assets/Old/C.mat", "move/delete", "//d/Assets/Old/C.mat", "//d/Assets/New/C.mat");

            var targets = P4Revert.Targets(new[] { moveAdd }, new[] { moveAdd, moveDelete });

            Assert.AreEqual("Assets/Old/C.mat", targets[0].OtherPath);
            CollectionAssert.AreEqual(new[] { "Assets/New/C.mat", "Assets/Old/C.mat" }, P4Revert.PathsToRevert(targets));
        }

        [Test]
        public void ConfirmMessage_Edit() =>
            Assert.AreEqual("Your changes to Assets/A.prefab will be lost.",
                P4Revert.ConfirmMessage(new[] { Target("Assets/A.prefab", "edit") }, 0));

        [Test]
        public void ConfirmMessage_Add() =>
            Assert.AreEqual("Assets/B.png will no longer be tracked (the file stays on disk).",
                P4Revert.ConfirmMessage(new[] { Target("Assets/B.png", "add") }, 0));

        [Test]
        public void ConfirmMessage_Delete() =>
            Assert.AreEqual("Assets/D.wav will be restored.",
                P4Revert.ConfirmMessage(new[] { Target("Assets/D.wav", "delete") }, 0));

        [Test]
        public void ConfirmMessage_Move() =>
            Assert.AreEqual("Assets/New/C.mat will move back to Assets/Old/C.mat.",
                P4Revert.ConfirmMessage(new[] { Target("Assets/New/C.mat", "move/add", "Assets/Old/C.mat") }, 0));

        [Test]
        public void ConfirmMessage_DirtyScene_AddsTheNote()
        {
            var message = P4Revert.ConfirmMessage(new[] { Target("Assets/Main.unity", "edit") }, 1);

            StringAssert.StartsWith("Your changes to Assets/Main.unity will be lost.", message);
            StringAssert.EndsWith(P4Revert.k_SceneNote, message);
        }

        [Test]
        public void ConfirmMessage_SeveralFiles_OneCombinedList_AndAMoveCountsOnce()
        {
            var targets = new List<RevertTarget>
            {
                Target("Assets/A.prefab", "edit"),
                Target("Assets/New/C.mat", "move/add", "Assets/Old/C.mat"),
                Target("Assets/Old/C.mat", "move/delete", "Assets/New/C.mat"),
            };

            var message = P4Revert.ConfirmMessage(targets, 0);

            Assert.AreEqual("Revert 2 files?\n\n" +
                            "• Your changes to Assets/A.prefab will be lost.\n" +
                            "• Assets/New/C.mat will move back to Assets/Old/C.mat.", message);
        }

        [Test]
        public void RevertUnchanged_OnlyForCheckedOutFiles()
        {
            Assert.IsTrue(P4Revert.CanRevertUnchanged("edit"));
            Assert.IsFalse(P4Revert.CanRevertUnchanged("add"));
            Assert.IsFalse(P4Revert.CanRevertUnchanged("delete"));
            Assert.IsFalse(P4Revert.CanRevertUnchanged("move/add"), "revert -a never reverts moves");
            Assert.IsFalse(P4Revert.ChangesFileOnDisk("add"), "reverting an add leaves the file, so a scene keeps its changes");
            Assert.IsTrue(P4Revert.ChangesFileOnDisk("edit"));
        }

        [Test]
        public void ChangedMessage_OneLine()
        {
            Assert.AreEqual("Assets/A.prefab has changes, not reverted.",
                P4Revert.ChangedMessage(new[] { "Assets/A.prefab" }));
            Assert.AreEqual("2 files have changes, not reverted: Assets/A.prefab, Assets/B.png",
                P4Revert.ChangedMessage(new[] { "Assets/A.prefab", "Assets/B.png" }));
        }
    }
}
