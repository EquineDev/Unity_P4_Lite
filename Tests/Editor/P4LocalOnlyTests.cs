using System.Linq;
using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for the local-only list: matching, skipped sync lines and the Inspector text.</summary>
    internal class P4LocalOnlyTests
    {
        [Test]
        public void Files_MatchExactly_WithTheirMeta_IgnoringCase()
        {
            var m = new LocalOnlyMatcher(new[] { "Assets/Settings/Local.asset" }, null, null);

            Assert.IsTrue(m.IsMatch("Assets/Settings/Local.asset"));
            Assert.IsTrue(m.IsMatch("Assets/Settings/Local.asset.meta"), "the .meta follows its asset");
            Assert.IsTrue(m.IsMatch("assets/settings/local.ASSET"));
            Assert.IsTrue(m.IsMatch("Assets\\Settings\\Local.asset"));
            Assert.IsFalse(m.IsMatch("Assets/Settings/Local.asset2"));
            Assert.IsFalse(m.IsMatch("Assets/Settings/Other.asset"));
        }

        [Test]
        public void Folders_MatchThemselvesAndEverythingInside()
        {
            var m = new LocalOnlyMatcher(null, new[] { "Assets/Generated" }, null);

            Assert.IsTrue(m.IsMatch("Assets/Generated"));
            Assert.IsTrue(m.IsMatch("Assets/Generated.meta"));
            Assert.IsTrue(m.IsMatch("Assets/Generated/Deep/a.txt"));
            Assert.IsFalse(m.IsMatch("Assets/GeneratedNot/a.txt"), "a folder isn't a name prefix");
        }

        [Test]
        public void Star_StaysWithinOneFolder()
        {
            var m = new LocalOnlyMatcher(null, null, new[] { "ProjectSettings/*.asset" });

            Assert.IsTrue(m.IsMatch("ProjectSettings/EditorSettings.asset"));
            Assert.IsFalse(m.IsMatch("ProjectSettings/Sub/EditorSettings.asset"));
            Assert.IsFalse(m.IsMatch("ProjectSettings/ProjectVersion.txt"));
        }

        [Test]
        public void DoubleStar_SpansFolders_AndATrailingOneIncludesTheFolder()
        {
            var m = new LocalOnlyMatcher(null, null, new[] { "Assets/Generated/**", "**/*.local.json" });

            Assert.IsTrue(m.IsMatch("Assets/Generated"));
            Assert.IsTrue(m.IsMatch("Assets/Generated/a/b/c.png"));
            Assert.IsTrue(m.IsMatch("Assets/Generated/a/b/c.png.meta"));
            Assert.IsTrue(m.IsMatch("settings.local.json"), "**/ also matches no folder at all");
            Assert.IsTrue(m.IsMatch("Assets/Config/user.local.json"));
            Assert.IsFalse(m.IsMatch("Assets/GeneratedX/a.png"));
        }

        [Test]
        public void Patterns_AreLiteral_ApartFromWildcards()
        {
            var m = new LocalOnlyMatcher(null, null, new[] { "Assets/My (Local)+[1].txt", "Assets/?.cfg" });

            Assert.IsTrue(m.IsMatch("Assets/My (Local)+[1].txt"));
            Assert.IsTrue(m.IsMatch("Assets/a.cfg"));
            Assert.IsFalse(m.IsMatch("Assets/ab.cfg"));
            Assert.IsFalse(m.IsMatch("Assets/x/a.cfg"));
        }

        [Test]
        public void Empty_MatchesNothing()
        {
            Assert.IsTrue(LocalOnlyMatcher.Empty.IsEmpty);
            Assert.IsFalse(LocalOnlyMatcher.Empty.IsMatch("Assets/a.txt"));
            Assert.IsTrue(new LocalOnlyMatcher(null, null, new[] { "  ", "" }).IsEmpty, "blank patterns are ignored");
        }

        [Test]
        public void SkipLine_LocalPath_GivesTheAssetPath()
        {
            var local = P4.ToLocal("Assets/Generated/a.txt");

            Assert.AreEqual("Assets/Generated/a.txt",
                P4Ops.AssetPathOfSkipLine("Can't clobber writable file " + local, null));
        }

        [Test]
        public void SkipLine_DepotPath_GivesTheAssetPath_UnderTheProjectsDepotRoot()
        {
            Assert.AreEqual("Assets/50% off.png",
                P4Ops.AssetPathOfSkipLine("//depot/Game/Assets/50%25 off.png#3 - is opened and not being changed",
                    "//depot/Game"));
            Assert.IsNull(P4Ops.AssetPathOfSkipLine("//other/Assets/a.png - is opened and not being changed", "//depot/Game"));
            Assert.IsNull(P4Ops.AssetPathOfSkipLine("Some other message", "//depot/Game"));
        }

        [Test]
        public void EntryInfo_Covers_DescribesFilesAndFolders()
        {
            Assert.AreEqual("File: Assets/a.asset (and its .meta)", LocalOnlyEntryInfo.Covers("Assets/a.asset", false));
            Assert.AreEqual("Folder: Assets/Gen and everything in it", LocalOnlyEntryInfo.Covers("Assets/Gen", true));
            Assert.AreEqual("Folder: Assets/Gen and everything in it · 3 files", LocalOnlyEntryInfo.Covers("Assets/Gen", true, 3));
            Assert.IsNull(LocalOnlyEntryInfo.Covers(null, false));
            Assert.AreEqual("Pattern matches 1 file", LocalOnlyEntryInfo.PatternMatches(1));
            Assert.AreEqual("Pattern matches no files yet", LocalOnlyEntryInfo.PatternMatches(0));
        }

        [Test]
        public void EntryInfo_GoodEntries_HaveNoProblems()
        {
            CollectionAssert.IsEmpty(LocalOnlyEntryInfo.Problems("Assets/Gen", false, null));
            CollectionAssert.IsEmpty(LocalOnlyEntryInfo.Problems(null, false, "ProjectSettings/*.asset"));
            CollectionAssert.IsEmpty(LocalOnlyEntryInfo.Problems(null, false, "Assets/Generated/**"));
            CollectionAssert.IsEmpty(LocalOnlyEntryInfo.Problems(null, false, "**/*.local.asset"));
            CollectionAssert.IsEmpty(LocalOnlyEntryInfo.Problems("Packages/com.x/a.asset", false, "/Assets/a.txt"));
        }

        [Test]
        public void EntryInfo_Problems_EmptyMissingAndBuiltIn()
        {
            CollectionAssert.AreEqual(new[] { LocalOnlyEntryInfo.k_Empty }, LocalOnlyEntryInfo.Problems(null, false, "  "));
            CollectionAssert.AreEqual(new[] { LocalOnlyEntryInfo.k_Missing }, LocalOnlyEntryInfo.Problems(null, true, null));
            StringAssert.Contains("built into Unity",
                LocalOnlyEntryInfo.Problems("Resources/unity_builtin_extra", false, null).Single());
            CollectionAssert.AreEqual(new[] { LocalOnlyEntryInfo.k_WholeAssets }, LocalOnlyEntryInfo.Problems("Assets", false, null));
        }

        [Test]
        public void EntryInfo_Problems_PatternsThatMatchNothingOrTooMuch()
        {
            Assert.AreEqual(LocalOnlyEntryInfo.k_Rooted, LocalOnlyEntryInfo.Problems(null, false, "C:/Game/Assets/a.txt").Single());
            Assert.AreEqual(LocalOnlyEntryInfo.k_Rooted, LocalOnlyEntryInfo.Problems(null, false, @"\\server\a.txt").Single());
            Assert.AreEqual(LocalOnlyEntryInfo.k_DotDot, LocalOnlyEntryInfo.Problems(null, false, "Assets/../a.txt").Single());
            Assert.AreEqual(LocalOnlyEntryInfo.k_TrailingSlash, LocalOnlyEntryInfo.Problems(null, false, "Assets/Gen/").Single());
            Assert.AreEqual(LocalOnlyEntryInfo.k_WholeAssets, LocalOnlyEntryInfo.Problems(null, false, "**").Single());
            Assert.AreEqual(LocalOnlyEntryInfo.k_WholeAssets, LocalOnlyEntryInfo.Problems(null, false, "Assets/**").Single());
            Assert.AreEqual(LocalOnlyEntryInfo.k_NoFolder, LocalOnlyEntryInfo.Problems(null, false, "*.asset").Single());
            Assert.AreEqual(2, LocalOnlyEntryInfo.Problems(null, true, "Assets/Gen/").Count, "asset and pattern problems both show");
        }

        [Test]
        public void EntryInfo_RepeatsEarlier_FlagsLaterCopiesOnly()
        {
            var repeats = LocalOnlyEntryInfo.RepeatsEarlier(new[] { "Assets/a", null, "assets\\A", "", "Assets/b", "Assets/a " });

            CollectionAssert.AreEqual(new[] { false, false, true, false, false, true }, repeats);
        }
    }
}
