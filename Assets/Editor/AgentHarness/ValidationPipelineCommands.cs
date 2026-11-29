using Unity.Pipeline.Commands;
using System;
using System.IO;
using System.Reflection;
using UnityEditor.TestTools.TestRunner.Api;

namespace RageQuitting.Editor.AgentHarness
{
    internal static class ValidationPipelineCommands
    {
        private static readonly MethodInfo IsUnityTestRunActive = typeof(TestRunnerApi).GetMethod(
            "IsRunActive", BindingFlags.NonPublic | BindingFlags.Static);

        internal static string GetTestRunState()
        {
            if (IsUnityTestRunActive == null) return "unknown";
            try
            {
                if ((bool)IsUnityTestRunActive.Invoke(null, null)) return "running";
                string projectRoot = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, ".."));
                string pendingRequest = Path.Combine(projectRoot, "Temp", "pipeline_test_request.json");
                try
                {
                    File.GetAttributes(pendingRequest);
                    return "running";
                }
                catch (FileNotFoundException) { return "idle"; }
                catch (DirectoryNotFoundException) { return "idle"; }
            }
            catch { return "unknown"; }
        }

        [CliCommand(
            "rq_quick_validators",
            "Run the two isolated RageQuitting quick validators and return structured results.",
            MainThreadRequired = true,
            Tags = new[] { "ragequitting/validation" })]
        public static QuickValidatorsResult RunQuickValidators()
        {
            return QuickValidatorsSuite.Validate();
        }

        [CliCommand(
            "rq_validation_context",
            "Return the read-only Unity Editor context used by the RageQuitting validation harness.",
            MainThreadRequired = true,
            Tags = new[] { "ragequitting/validation" })]
        public static ValidationEditorContext GetValidationContext()
        {
            return ValidationEditorContextService.Capture();
        }

        [CliCommand(
            "rq_check_scene_dirty",
            "Compare a loaded scene with its serialized file and optionally save only when unchanged.",
            MainThreadRequired = true,
            Tags = new[] { "ragequitting/validation" })]
        public static SceneDirtyCheckResult CheckSceneDirty(
            [CliArg("path", "Optional path of a loaded scene; defaults to the active scene.")] string path = "",
            [CliArg("save_if_unchanged", "Save the scene only after proving its serialized bytes are unchanged.")] bool saveIfUnchanged = false)
        {
            if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode || UnityEditor.EditorApplication.isCompiling || UnityEditor.EditorApplication.isUpdating)
                return SceneDirtyCheck.Blocked("editor_not_idle", "Scene checks require an idle EditMode Editor.");
            string testState = GetTestRunState();
            if (testState != "idle")
                return SceneDirtyCheck.Blocked(testState == "running" ? "unity_test_runner_active" : "unity_test_runner_status_unavailable",
                    testState == "running" ? "A Unity Test Runner run is active or pending." : "Could not verify whether a Unity Test Runner run is active.");
            return SceneDirtyCheck.Run(path, saveIfUnchanged);
        }
    }
}
