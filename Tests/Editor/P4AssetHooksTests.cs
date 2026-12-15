using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace P4Lite.Editor.Tests
{
    /// <summary>Checks that Unity can find the hooks. It calls them by name through reflection.</summary>
    internal class P4AssetHooksTests
    {
        [Test]
        public void TypeCache_FindsTheInternalProcessor()
        {
            CollectionAssert.Contains(TypeCache.GetTypesDerivedFrom<AssetModificationProcessor>().ToList(), typeof(P4AssetHooks));
        }

        [TestCase("OnWillSaveAssets")]
        [TestCase("OnWillCreateAsset")]
        [TestCase("OnWillMoveAsset")]
        [TestCase("OnWillDeleteAsset")]
        public void Callback_IsAStaticMethodWithTheNameUnityLooksFor(string name)
        {
            var method = typeof(P4AssetHooks).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.IsNotNull(method, $"{name} not found");
        }

        // Unity looks for exactly this signature (2021.3 and 6000.2) and skips the method otherwise.
        [Test]
        public void MakeEditable_HasTheSignatureUnityLooksFor()
        {
            var method = typeof(P4AssetHooks).GetMethod("MakeEditable",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.IsNotNull(method, "MakeEditable not found");
            Assert.AreEqual(typeof(bool), method.ReturnType);
            CollectionAssert.AreEqual(new[] { typeof(string[]), typeof(string), typeof(List<string>) },
                method.GetParameters().Select(p => p.ParameterType).ToArray());
        }

        // P4 Lite is off in batch mode, so Unity's own checkout request goes ahead untouched.
        [Test]
        public void MakeEditable_InBatchMode_LetsEverythingThrough()
        {
            Assume.That(Application.isBatchMode, "batch mode only");
            var notEditable = new List<string>();
            Assert.IsTrue(AssetDatabase.MakeEditable(new[] { "Assets/NotThere.prefab" }, null, notEditable));
            CollectionAssert.IsEmpty(notEditable);
        }
    }
}
