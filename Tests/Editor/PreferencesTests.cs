using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace P4Lite.Editor.Tests
{
    /// <summary>Tests for the Preferences page layout and the project's local-only list setting.</summary>
    internal class PreferencesTests
    {
        [Test]
        public void LabelWidth_FollowsTheWidestLabel_WithinLimits()
        {
            Assert.AreEqual(PreferencesLayout.k_MinLabelWidth, PreferencesLayout.LabelWidth(new[] { 40f, 60f }));
            Assert.AreEqual(PreferencesLayout.k_MinLabelWidth, PreferencesLayout.LabelWidth(new float[0]));
            Assert.AreEqual(250f + PreferencesLayout.k_LabelGap, PreferencesLayout.LabelWidth(new[] { 100f, 250f }));
            Assert.AreEqual(PreferencesLayout.k_MaxLabelWidth, PreferencesLayout.LabelWidth(new[] { 900f }));
        }

        [Test]
        public void FitLabelWidth_GivesWayOnANarrowPage_DownToTheMinimum()
        {
            Assert.AreEqual(257f, PreferencesLayout.FitLabelWidth(257f, 550f), "room enough");
            Assert.AreEqual(185f, PreferencesLayout.FitLabelWidth(257f, 345f), "leaves the minimum field width");
            Assert.AreEqual(PreferencesLayout.k_MinLabelWidth, PreferencesLayout.FitLabelWidth(257f, 200f));
        }

        [Test]
        public void WithIndent_AddsOneIndentPerLevel()
        {
            Assert.AreEqual(100f, PreferencesLayout.WithIndent(100f, 0));
            Assert.AreEqual(100f + 2 * PreferencesLayout.k_IndentWidth, PreferencesLayout.WithIndent(100f, 2));
        }

        [Test]
        public void SaveBlockLabel_FitsTheLabelColumn()
        {
            var label = Label("s_SaveBlockLabel");
            var width = PreferencesLayout.WithIndent(EditorStyles.label.CalcSize(label).x, 1);

            Assert.LessOrEqual(width + PreferencesLayout.k_LabelGap, PreferencesLayout.k_MaxLabelWidth);
            Assert.AreEqual("Block saves if others have it checked out", label.text);
        }

        [Test]
        public void EveryLabelOnThePage_HasATooltip()
        {
            var fields = typeof(P4SettingsProvider).GetFields(BindingFlags.Static | BindingFlags.NonPublic)
                .Where(f => f.FieldType == typeof(GUIContent)).ToList();

            Assert.Greater(fields.Count, 20);
            foreach (var f in fields)
            {
                Assert.IsNotEmpty(((GUIContent)f.GetValue(null)).tooltip, f.Name);
            }
            var legend = (GUIContent[])typeof(P4SettingsProvider)
                .GetField("s_LegendLabels", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            Assert.IsTrue(legend.All(l => !string.IsNullOrEmpty(l.tooltip)));
        }

        [Test]
        public void ProjectSettings_RoundTrip()
        {
            P4ProjectSettings.Parse(P4ProjectSettings.Format(true, "0123abcd"), out var isSet, out var guid);
            Assert.IsTrue(isSet);
            Assert.AreEqual("0123abcd", guid);

            P4ProjectSettings.Parse(P4ProjectSettings.Format(true, null), out isSet, out guid);
            Assert.IsTrue(isSet, "none is a choice too");
            Assert.AreEqual(string.Empty, guid);
        }

        [Test]
        public void ProjectSettings_MissingOrBad_CountsAsNotSet()
        {
            foreach (var json in new[] { null, "", "   ", "not json", "{}" })
            {
                P4ProjectSettings.Parse(json, out var isSet, out var guid);
                Assert.IsFalse(isSet, json ?? "null");
                Assert.AreEqual(string.Empty, guid);
            }
        }

        [Test]
        public void ListStatus_SaysWhichListIsUsedAndWhy()
        {
            const string a = "Assets/A.asset";
            const string b = "Assets/B.asset";

            StringAssert.StartsWith("P4 Lite uses this list:", LocalOnlyEntryInfo.ListStatus(a, a, true));
            StringAssert.Contains("first one found", LocalOnlyEntryInfo.ListStatus(a, a, false));
            StringAssert.Contains($"The project uses {b}", LocalOnlyEntryInfo.ListStatus(a, b, true));
            StringAssert.Contains("because none is chosen", LocalOnlyEntryInfo.ListStatus(a, b, false));
            StringAssert.Contains("set to none", LocalOnlyEntryInfo.ListStatus(a, null, true));
        }

        private static GUIContent Label(string field)
        {
            return (GUIContent)typeof(P4SettingsProvider).GetField(field, BindingFlags.Static | BindingFlags.NonPublic)
                .GetValue(null);
        }
    }
}
