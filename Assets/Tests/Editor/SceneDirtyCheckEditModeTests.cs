using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RageQuitting.Tests.Editor
{
    public sealed class SceneDirtyCheckEditModeTests
    {
        private static string FixtureDirectory => "Assets/Tests/SceneDirtyCheckTemp_" + TestRunId;
        private static string TestRunId = Guid.NewGuid().ToString("N");
        private static Type Service => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("RageQuitting.Editor.AgentHarness.SceneDirtyCheck", false))
            .FirstOrDefault(type => type != null);

        [Test]
        public void CleanScene_ReturnsClean()
        {
            WithSavedScene(scene =>
            {
                object commandResult = InvokePipelineCommand(scene.path, false);
                Assert.That(Field(commandResult, "status"), Is.EqualTo("blocked"));
                Assert.That(Field(commandResult, "reason"), Is.EqualTo("unity_test_runner_active"));
                object result = Run(scene.path, false);
                Assert.That(Field(result, "status"), Is.EqualTo("clean"));
                Assert.That(Field(result, "dirtyBefore"), Is.EqualTo(false));
                Assert.That(Field(result, "dirtyAfter"), Is.EqualTo(false));
            });
        }

        [Test]
        public void FlagOnlyDirtyScene_IsDiagnosedAndCanSaveWhenBytesMatch()
        {
            WithSavedScene(scene =>
            {
                byte[] saved = File.ReadAllBytes(scene.path);
                EditorSceneManager.MarkSceneDirty(scene);
                object diagnostic = Run(scene.path, false);
                Assert.That(Field(diagnostic, "status"), Is.EqualTo("identical"));
                Assert.That(Field(diagnostic, "dirtyBefore"), Is.EqualTo(true));
                Assert.That(Field(diagnostic, "reason"), Is.EqualTo("dirty_flag_only_or_unknown_origin"));
                object savedResult = Run(scene.path, true);
                Assert.That(Field(savedResult, "status"), Is.EqualTo("saved"));
                Assert.That(File.ReadAllBytes(scene.path), Is.EqualTo(saved));
                Assert.That(scene.isDirty, Is.False);
            });
        }

        [Test]
        public void SerializedChange_BlocksSaveAndPreservesOriginalBytes()
        {
            WithSavedScene(scene =>
            {
                byte[] original = File.ReadAllBytes(scene.path);
                GameObject changed = new GameObject("serialized change");
                SceneManager.MoveGameObjectToScene(changed, scene);
                EditorSceneManager.MarkSceneDirty(scene);
                object result = Run(scene.path, true);
                Assert.That(Field(result, "status"), Is.EqualTo("blocked"));
                Assert.That(Field(result, "reason"), Is.EqualTo("serialized_bytes_differ"));
                Assert.That(File.ReadAllBytes(scene.path), Is.EqualTo(original));
            });
        }

        [Test]
        public void AdditivePathTargetsRequestedSceneAndPreservesDirtySibling()
        {
            WithSavedScene(target =>
            {
                Scene sibling = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                try
                {
                    SceneManager.SetActiveScene(sibling);
                    EditorSceneManager.MarkSceneDirty(sibling);
                    EditorSceneManager.MarkSceneDirty(target);
                    object result = Run(target.path, false);
                    Assert.That(Field(result, "status"), Is.EqualTo("identical"));
                    object savedResult = Run(target.path, true);
                    Assert.That(Field(savedResult, "status"), Is.EqualTo("saved"));
                    Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(sibling));
                    Assert.That(sibling.isDirty, Is.True);
                    Assert.That(target.isDirty, Is.False);
                }
                finally { if (sibling.IsValid() && sibling.isLoaded) EditorSceneManager.CloseScene(sibling, true); }
            });
        }

        [Test]
        public void UntitledAndMissingScenesAreBlocked()
        {
            WithSavedScene(scene =>
            {
                Scene untitled = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                try
                {
                    SceneManager.SetActiveScene(untitled);
                    object untitledResult = Run(string.Empty, false);
                    Assert.That(Field(untitledResult, "status"), Is.EqualTo("blocked"));
                }
                finally
                {
                    if (untitled.IsValid() && untitled.isLoaded) EditorSceneManager.CloseScene(untitled, true);
                    if (scene.IsValid() && scene.isLoaded) SceneManager.SetActiveScene(scene);
                }
                string heldPath = scene.path + ".held";
                File.Move(scene.path, heldPath);
                try
                {
                    object missingResult = Run(scene.path, false);
                    Assert.That(Field(missingResult, "status"), Is.EqualTo("blocked"));
                    Assert.That(Field(missingResult, "reason"), Is.EqualTo("scene_file_missing"));
                }
                finally { if (File.Exists(heldPath)) File.Move(heldPath, scene.path); }
            });
        }

        [Test]
        public void ByteComparisonReportsLineEndingAndFormatDifferences()
        {
            byte[] lf = System.Text.Encoding.UTF8.GetBytes("%YAML 1.1\n--- !u!1 &1\nGameObject:\n");
            byte[] crlf = System.Text.Encoding.UTF8.GetBytes("%YAML 1.1\r\n--- !u!1 &1\r\nGameObject:\r\n");
            MethodInfo describe = Service.GetMethod("DescribeDifference", BindingFlags.NonPublic | BindingFlags.Static);
            object[] args = { lf, crlf, "yaml", null };
            string[] differences = (string[])describe.Invoke(null, args);
            Assert.That(args[3], Is.Not.Null);
            Assert.That(differences.Any(line => line.Contains("content is unchanged") && line.Contains("line endings")), Is.True);
            Assert.That(args[3], Is.EqualTo(9));
        }

        [Test]
        public void BinaryComparisonReportsFormatSizeAndFirstOffset()
        {
            byte[] original = { 0, 1, 2, 3, 4 };
            byte[] candidate = { 0, 1, 9, 3, 4, 5 };
            MethodInfo describe = Service.GetMethod("DescribeDifference", BindingFlags.NonPublic | BindingFlags.Static);
            object[] args = { original, candidate, "binary", null };
            string[] differences = (string[])describe.Invoke(null, args);
            Assert.That(args[3], Is.EqualTo((long?)2));
            Assert.That(differences.Any(line => line.Contains("format=binary")), Is.True);
            Assert.That(differences.Any(line => line.Contains("size=5->6")), Is.True);
            Assert.That(differences.Any(line => line.Contains("firstDifferingByteOffset=2")), Is.True);
        }

        [Test]
        public void YamlComparisonFindsChangesBeyondFirstSixDocuments()
        {
            string original = "%YAML 1.1\n" + string.Join("\n", Enumerable.Range(1, 10).Select(id => "--- !u!1 &" + id + "\nGameObject:\n  m_Name: Old" + id));
            string candidate = "%YAML 1.1\n" + string.Join("\n", Enumerable.Range(1, 10).Select(id => "--- !u!1 &" + id + "\nGameObject:\n  m_Name: " + (id == 10 ? "Changed" : "Old" + id)));
            MethodInfo describe = Service.GetMethod("DescribeDifference", BindingFlags.NonPublic | BindingFlags.Static);
            object[] args = { System.Text.Encoding.UTF8.GetBytes(original), System.Text.Encoding.UTF8.GetBytes(candidate), "yaml", null };
            string[] differences = (string[])describe.Invoke(null, args);
            Assert.That(differences.Any(line => line.Contains("fileID=10") && line.Contains("modified")), Is.True);
        }

        private static void WithSavedScene(Action<Scene> action)
        {
            Scene originalActive = SceneManager.GetActiveScene();
            string path = FixtureDirectory + "/Fixture_" + Guid.NewGuid().ToString("N") + ".unity";
            Scene scene = default;
            bool replacedRunnerBootstrap = false;
            try
            {
                if (SceneManager.sceneCount == 1 && originalActive.IsValid() && string.IsNullOrEmpty(originalActive.path))
                {
                    Assert.That(originalActive.isDirty, Is.False, "The only loaded untitled scene is dirty; refusing to replace it.");
                    object runnerGuard = InvokePipelineCommand(string.Empty, false);
                    Assert.That(Field(runnerGuard, "reason"), Is.EqualTo("unity_test_runner_active"),
                        "A sole untitled scene can only be replaced when Unity Test Runner owns the bootstrap.");
                    Directory.CreateDirectory(FixtureDirectory);
                    scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    replacedRunnerBootstrap = true;
                    Assert.That(EditorSceneManager.SaveScene(scene, path), Is.True, "Could not save the test-owned single-scene fixture.");
                }
                else
                {
                    if (originalActive.IsValid() && string.IsNullOrEmpty(originalActive.path))
                        Assert.Fail("An untitled scene among multiple loaded scenes is not a recognized test-runner bootstrap; refusing to change scene setup.");
                    if (!Directory.Exists(FixtureDirectory)) Directory.CreateDirectory(FixtureDirectory);
                    scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                    Assert.That(EditorSceneManager.SaveScene(scene, path), Is.True);
                    SceneManager.SetActiveScene(scene);
                }
                action(scene);
            }
            finally
            {
                if (replacedRunnerBootstrap)
                {
                    EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                }
                else
                {
                    if (scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
                    if (originalActive.IsValid() && originalActive.isLoaded) SceneManager.SetActiveScene(originalActive);
                }
                if (Directory.Exists(FixtureDirectory))
                {
                    foreach (string ownedFile in Directory.GetFiles(FixtureDirectory)) File.Delete(ownedFile);
                    Directory.Delete(FixtureDirectory);
                }
                string metaPath = FixtureDirectory + ".meta";
                if (File.Exists(metaPath)) File.Delete(metaPath);
                AssetDatabase.Refresh();
                TestRunId = Guid.NewGuid().ToString("N");
            }
        }

        private static object Run(string path, bool save)
        {
            string tempRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "SceneDirtyCheck"));
            string[] before = Directory.Exists(tempRoot) ? Directory.GetDirectories(tempRoot).OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToArray() : Array.Empty<string>();
            object result = Service.GetMethod("Run", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { path, save });
            string[] after = Directory.Exists(tempRoot) ? Directory.GetDirectories(tempRoot).OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToArray() : Array.Empty<string>();
            Assert.That(after, Is.EqualTo(before), "SceneDirtyCheck left behind a newly created temporary comparison directory.");
            return result;
        }

        private static object InvokePipelineCommand(string path, bool save)
        {
            string tempRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "SceneDirtyCheck"));
            string[] before = Directory.Exists(tempRoot) ? Directory.GetDirectories(tempRoot).OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToArray() : Array.Empty<string>();
            Type commandType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("RageQuitting.Editor.AgentHarness.ValidationPipelineCommands", false))
                .FirstOrDefault(type => type != null);
            MethodInfo command = commandType.GetMethod("CheckSceneDirty", BindingFlags.Public | BindingFlags.Static);
            object result = command.Invoke(null, new object[] { path, save });
            string[] after = Directory.Exists(tempRoot) ? Directory.GetDirectories(tempRoot).OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToArray() : Array.Empty<string>();
            Assert.That(after, Is.EqualTo(before), "A command blocked during test execution must not create comparison files.");
            return result;
        }

        private static object Field(object value, string field)
        {
            return value.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance).GetValue(value);
        }
    }
}
