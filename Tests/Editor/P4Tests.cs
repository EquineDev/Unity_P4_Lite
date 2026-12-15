using System.IO;
using NUnit.Framework;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for the helpers in <see cref="P4"/>.</summary>
    internal class P4Tests
    {
        [Test]
        public void ParseZtag_SplitsRecordsOnBlankLines()
        {
            var output = "... depotFile //depot/a.txt\n... action edit\n\n... depotFile //depot/b.txt\n... headRev 3\n";

            var records = P4.ParseZtag(output);

            Assert.AreEqual(2, records.Count);
            Assert.AreEqual("//depot/a.txt", records[0]["depotFile"]);
            Assert.AreEqual("edit", records[0]["action"]);
            Assert.AreEqual("3", records[1]["headRev"]);
        }

        [Test]
        public void ParseZtag_HandlesCrLfAndKeysWithoutValues()
        {
            var output = "... depotFile //depot/a b.txt\r\n... isMapped\r\n\r\n";

            var records = P4.ParseZtag(output);

            Assert.AreEqual(1, records.Count);
            Assert.AreEqual("//depot/a b.txt", records[0]["depotFile"]);
            Assert.AreEqual("", records[0]["isMapped"]);
        }

        [Test]
        public void ParseZtag_IgnoresLinesWithoutThePrefix()
        {
            Assert.AreEqual(0, P4.ParseZtag("//depot/a.txt - file(s) up-to-date.\n").Count);
        }

        [Test]
        public void Escape_EncodesPerforceWildcards()
        {
            Assert.AreEqual("a%40b%23c%25d%2Ae", P4.Escape("a@b#c%d*e"));
        }

        [TestCase("plain/path.txt")]
        [TestCase("icon@2x.png")]
        [TestCase("100%.asset")]
        [TestCase("already%40escaped")]
        public void Unescape_ReversesEscape(string path)
        {
            Assert.AreEqual(path, P4.Unescape(P4.Escape(path)));
        }

        [TestCase("Assets/Textures/a.png", true)]
        [TestCase("Packages/com.example/Runtime/a.cs", true)]
        [TestCase("Assets/Textures/a.png.meta", false)]
        [TestCase("ProjectSettings/ProjectSettings.asset", false)]
        public void NeedsMeta(string assetPath, bool expected)
        {
            Assert.AreEqual(expected, P4.NeedsMeta(assetPath));
        }

        [Test]
        public void ToAssetPath_InsideProject_ReturnsProjectRelativePath()
        {
            var local = Path.Combine(P4.ProjectRoot, "Assets", "Textures", "a.png");
            Assert.AreEqual("Assets/Textures/a.png", P4.ToAssetPath(local));
        }

        [Test]
        public void ToAssetPath_OutsideProject_ReturnsNull()
        {
            var parent = Path.GetDirectoryName(P4.ProjectRoot);
            Assert.IsNull(P4.ToAssetPath(Path.Combine(parent, "SomeOtherProject", "Assets", "a.png")));
            // A sibling folder that starts with the same name is outside the project.
            Assert.IsNull(P4.ToAssetPath(P4.ProjectRoot + "Other" + Path.DirectorySeparatorChar + "a.png"));
        }

        [Test]
        public void Specs_File_AddsMetaFile()
        {
            var specs = P4.Specs(new[] { "Assets/does-not-exist.png" });

            var local = P4.ToLocal("Assets/does-not-exist.png");
            CollectionAssert.AreEqual(new[] { P4.Escape(local), P4.Escape(local + ".meta") }, specs);
        }

        [Test]
        public void Specs_WithoutMeta_ReturnsOnlyTheFile()
        {
            var specs = P4.Specs(new[] { "Assets/does-not-exist.png" }, includeMeta: false);

            Assert.AreEqual(1, specs.Count);
        }

        [Test]
        public void Specs_Folder_BecomesFolderWildcardPlusMeta()
        {
            const string folder = "Packages/com.p4lite.editor/Editor";

            var specs = P4.Specs(new[] { folder });

            var local = P4.ToLocal(folder);
            CollectionAssert.AreEqual(new[] { Path.Combine(P4.Escape(local), "..."), P4.Escape(local + ".meta") }, specs);
        }

        [Test]
        public void Specs_EscapesWildcardsAndRemovesDuplicates()
        {
            var specs = P4.Specs(new[] { "Assets/icon@2x.png", "Assets/icon@2x.png" });

            Assert.AreEqual(2, specs.Count);
            StringAssert.Contains("icon%402x.png", specs[0]);
        }

        [Test]
        public void Problems_FiltersBenignMessages()
        {
            var result = new P4Result
            {
                ExitCode = 1,
                Errors = "//depot/a.txt - file(s) not opened on this client.\n" +
                         "//depot/b.txt - file(s) up-to-date.\n" +
                         "Perforce password (P4PASSWD) invalid or unset.\n",
            };

            CollectionAssert.AreEqual(new[] { "Perforce password (P4PASSWD) invalid or unset." }, P4.Problems(result));
        }

        [Test]
        public void Quote_WrapsInDoubleQuotes()
        {
            Assert.AreEqual("\"a b\"", P4.Quote("a b"));
        }
    }
}
