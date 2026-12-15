using System.Collections.Generic;
using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for <see cref="FirstEditCheckOut"/>.</summary>
    internal class FirstEditCheckOutTests
    {
        private const string k_Timeline = "Assets/Cutscenes/Intro.playable";
        private const string k_Prefab = "Assets/Characters/Hero.prefab";

        private static readonly List<StaleFile> s_NoStale = new List<StaleFile>();
        private static readonly List<OtherOpen> s_NoOthers = new List<OtherOpen>();

        private static FirstEditStep Decide(string path, bool seen = false, bool localOnly = false, bool connected = true,
            bool readOnly = true)
        {
            return FirstEditCheckOut.Decide(path, seen, localOnly, connected, _ => readOnly);
        }

        [Test]
        public void OnlyTimelinesAndPrefabs_AreWatched()
        {
            Assert.IsTrue(FirstEditCheckOut.IsWatched(k_Timeline));
            Assert.IsTrue(FirstEditCheckOut.IsWatched("Assets/A.PLAYABLE"));
            Assert.IsTrue(FirstEditCheckOut.IsWatched(k_Prefab));
            Assert.IsTrue(FirstEditCheckOut.IsWatched("Assets/B.Prefab"));
            Assert.IsFalse(FirstEditCheckOut.IsWatched("Assets/Main.unity"));
            Assert.IsFalse(FirstEditCheckOut.IsWatched("Assets/Hero.prefab.meta"));
            Assert.IsFalse(FirstEditCheckOut.IsWatched("Assets/Intro.playable.meta"));
            Assert.IsFalse(FirstEditCheckOut.IsWatched(null));
            Assert.AreEqual(FirstEditStep.Ignore, Decide("Assets/Main.unity"));
            Assert.AreEqual(FirstEditStep.CheckOut, Decide(k_Prefab));
        }

        [Test]
        public void LockedPrefab_SaysToTurnOffAutoSave()
        {
            Assert.AreEqual("Prefab locked by bob@bob-pc", FirstEditCheckOut.LockedTitle(k_Prefab, "bob@bob-pc"));
            Assert.AreEqual("Timeline locked by bob@bob-pc", FirstEditCheckOut.LockedTitle(k_Timeline, "bob@bob-pc"));
            var message = FirstEditCheckOut.LockedMessage(k_Prefab, "bob@bob-pc");
            StringAssert.StartsWith(k_Prefab + " is locked by bob@bob-pc – you won't be able to save your changes.", message);
            StringAssert.Contains(P4SaveBlock.k_PrefabAdvice, message);
            StringAssert.EndsWith("You won't be told again this session.", message);
            StringAssert.DoesNotContain("Auto Save", FirstEditCheckOut.LockedMessage(k_Timeline, "bob@bob-pc"));
        }

        [Test]
        public void UnlockedReadOnlyTimeline_IsCheckedOutInTheBackground()
        {
            Assert.AreEqual(FirstEditStep.CheckOut, Decide(k_Timeline));
            Assert.AreEqual(FirstEditResult.CheckedOut, FirstEditCheckOut.Result(s_NoStale, s_NoOthers, stillReadOnly: true));
        }

        [Test]
        public void OnlyTheFirstEditOfASession_Counts()
        {
            Assert.AreEqual(FirstEditStep.Ignore, Decide(k_Timeline, seen: true));

            var seen = FirstEditCheckOut.ParseSeen(FirstEditCheckOut.FormatSeen(new[] { k_Timeline, "Assets/B.playable" }));
            Assert.IsTrue(seen.Contains("assets/cutscenes/intro.playable"));
            Assert.AreEqual(2, seen.Count);
            Assert.AreEqual(0, FirstEditCheckOut.ParseSeen("").Count);
        }

        [Test]
        public void LocalOnlyTimeline_DoesNothing()
        {
            bool diskRead = false;
            var step = FirstEditCheckOut.Decide(k_Timeline, seen: false, localOnly: true, connected: true,
                isReadOnly: _ => diskRead = true);

            Assert.AreEqual(FirstEditStep.Ignore, step);
            Assert.IsFalse(diskRead);
        }

        [Test]
        public void WritableTimeline_IsLeftAlone_AndOffline_WaitsForALaterEdit()
        {
            Assert.AreEqual(FirstEditStep.Ignore, Decide(k_Timeline, readOnly: false));
            Assert.AreEqual(FirstEditStep.Later, Decide(k_Timeline, connected: false));
        }

        [Test]
        public void LockedTimeline_WarnsAtOnce_AndItsSaveIsBlocked()
        {
            var others = new List<OtherOpen>
            {
                new OtherOpen { DepotFile = "//test/Game/" + k_Timeline, User = "bob", Client = "bob-pc", ExclusiveLock = true },
            };
            var stale = new List<StaleFile> { new StaleFile { DepotFile = "//test/Game/" + k_Timeline, HaveRev = "1", HeadRev = "2" } };

            Assert.AreEqual(FirstEditResult.Locked, FirstEditCheckOut.Result(s_NoStale, others, stillReadOnly: true));
            Assert.AreEqual(FirstEditResult.Locked, FirstEditCheckOut.Result(stale, others, stillReadOnly: true), "a lock wins");

            var who = FirstEditCheckOut.LockHolder(others);
            Assert.AreEqual("bob@bob-pc", who);
            StringAssert.StartsWith(k_Timeline + " is locked by bob@bob-pc – you won't be able to save your changes.",
                FirstEditCheckOut.LockedMessage(k_Timeline, who));
            Assert.AreEqual("[P4] " + k_Timeline + " is locked by bob@bob-pc – you won't be able to save your changes.",
                FirstEditCheckOut.LockedLine(k_Timeline, who));

            // The save hook still refuses a locked file.
            Assert.IsTrue(P4SaveBlock.Blocks(P4SaveBlockMode.ExclusiveOnly, exclusive: true));
            Assert.IsTrue(P4SaveBlock.Blocks(P4SaveBlockMode.AnyCheckout, exclusive: true));
        }

        [Test]
        public void StaleTimeline_GetsTheQuestion_WithTheDiscardNote()
        {
            var stale = new List<StaleFile> { new StaleFile { DepotFile = "//test/Game/" + k_Timeline, HaveRev = "1", HeadRev = "2" } };

            Assert.AreEqual(FirstEditResult.Ask, FirstEditCheckOut.Result(stale, s_NoOthers, stillReadOnly: true));
            StringAssert.Contains("Get Latest & Check Out reloads it", FirstEditCheckOut.StaleNote(k_Timeline));
            StringAssert.Contains("discards that change", FirstEditCheckOut.StaleNote(k_Timeline));

            // A save checked it out while the check was running.
            Assert.AreEqual(FirstEditResult.AlreadyWritable, FirstEditCheckOut.Result(stale, s_NoOthers, stillReadOnly: false));
        }

        [Test]
        public void OpenedElsewhereWithoutALock_GetsTheQuestion()
        {
            var others = new List<OtherOpen> { new OtherOpen { DepotFile = "//x", User = "ann", Client = "ann_ws" } };

            Assert.AreEqual(FirstEditResult.Ask, FirstEditCheckOut.Result(s_NoStale, others, stillReadOnly: true));
            Assert.AreEqual(P4LockDialogs.k_Someone, FirstEditCheckOut.LockHolder(others), "no lock, no holder");
        }
    }
}
