using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RageQuitting.Editor.AgentHarness
{
    [Serializable]
    internal sealed class SceneDirtyCheckResult
    {
        public string status;
        public string scenePath;
        public bool dirtyBefore;
        public bool dirtyAfter;
        public string reason;
        public string message;
        public string serializedFormat;
        public long currentSize;
        public long candidateSize;
        public long? firstDifferingByteOffset;
        public string[] differences;
    }

    internal static class SceneDirtyCheck
    {
        private const int MaxDifferences = 12;
        private const int MaxLineLength = 180;

        public static SceneDirtyCheckResult Run(string requestedPath, bool saveIfUnchanged)
        {
            Scene scene = default;
            string tempDirectory = null;
            bool dirtyBefore = false;
            string scenePath = string.Empty;
            try
            {
                string blocked = GetBlockedReason();
                if (blocked != null) return Result("blocked", scenePath, false, false, blocked, blocked);

                scene = ResolveScene(requestedPath);
                if (!scene.IsValid() || !scene.isLoaded)
                    return Result("blocked", scenePath, false, false, "scene_not_loaded", "The requested scene is not loaded.");

                scenePath = scene.path ?? string.Empty;
                dirtyBefore = scene.isDirty;
                if (string.IsNullOrWhiteSpace(scenePath))
                    return Result("blocked", scenePath, dirtyBefore, dirtyBefore, "untitled_scene", "Untitled scenes cannot be compared to a serialized project file.");
                if (!scenePath.StartsWith("Assets/", StringComparison.Ordinal))
                    return Result("blocked", scenePath, dirtyBefore, dirtyBefore, "scene_path_outside_project", "Only a project-relative Assets scene can be checked.");
                if (EditorSceneManager.IsPreviewScene(scene) || PrefabStageUtility.GetCurrentPrefabStage() != null)
                    return Result("blocked", scenePath, dirtyBefore, dirtyBefore, "preview_or_prefab_stage", "Preview scenes and Prefab Stage are not eligible for comparison or saving.");

                string absolutePath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", scenePath));
                if (!File.Exists(absolutePath))
                    return Result("blocked", scenePath, dirtyBefore, dirtyBefore, "scene_file_missing", "The serialized scene file does not exist.");
                byte[] originalBytes = File.ReadAllBytes(absolutePath);
                tempDirectory = Path.Combine("Temp", "SceneDirtyCheck", Guid.NewGuid().ToString("N"));
                string tempAbsoluteDirectory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", tempDirectory));
                Directory.CreateDirectory(tempAbsoluteDirectory);
                string candidatePath = Path.Combine(tempDirectory, Path.GetFileName(scenePath)).Replace('\\', '/');
                if (!EditorSceneManager.SaveScene(scene, candidatePath, true))
                    return Result("error", scenePath, dirtyBefore, scene.isDirty, "candidate_serialization_failed", "Unity could not serialize the loaded scene to the temporary comparison file.");

                string candidateAbsolutePath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", candidatePath));
                if (!File.Exists(candidateAbsolutePath))
                    return Result("error", scenePath, dirtyBefore, scene.isDirty, "candidate_missing", "Unity reported a successful copy but did not create the temporary scene file.");
                byte[] candidateBytes = File.ReadAllBytes(candidateAbsolutePath);
                string format = DetectFormat(originalBytes, candidateBytes);
                bool identical = originalBytes.SequenceEqual(candidateBytes);
                SceneDirtyCheckResult result = Result(identical ? (dirtyBefore ? "identical" : "clean") : "different",
                    scenePath, dirtyBefore, scene.isDirty, identical ? (dirtyBefore ? "dirty_flag_only_or_unknown_origin" : "serialized_bytes_match") : "serialized_bytes_differ",
                    identical ? (dirtyBefore ? "Serialized bytes match. The dirty flag may be flag-only; its origin is unknown." : "Scene is clean and its serialized bytes match.") : "The current serialized scene differs from the loaded scene.");
                result.serializedFormat = format;
                result.currentSize = originalBytes.LongLength;
                result.candidateSize = candidateBytes.LongLength;
                if (!identical) result.differences = DescribeDifference(originalBytes, candidateBytes, format, out result.firstDifferingByteOffset);
                if (!identical)
                {
                    if (saveIfUnchanged)
                    {
                        result.status = "blocked";
                        result.reason = "serialized_bytes_differ";
                        result.message = "Save was refused because the loaded scene serializes differently from the target file.";
                    }
                    return result;
                }

                if (!saveIfUnchanged || !dirtyBefore) return result;

                if ((File.GetAttributes(absolutePath) & FileAttributes.ReadOnly) != 0 || !AssetDatabase.IsOpenForEdit(scenePath))
                {
                    result.status = "blocked";
                    result.reason = "scene_file_not_writable";
                    result.message = "Serialized bytes match, but the scene asset is not open for edit.";
                    return result;
                }

                // Revalidate the target immediately before the only permitted write.
                if (!File.ReadAllBytes(absolutePath).SequenceEqual(originalBytes))
                {
                    return UpdateResult(result, "blocked", "target_changed_before_save", "The scene file changed after comparison; no write was made.", scene);
                }
                if (!scene.IsValid() || !scene.isLoaded || scene.path != scenePath || !scene.isDirty)
                {
                    return UpdateResult(result, "blocked", "scene_state_changed_before_save", "The loaded scene changed state after comparison; no write was made.", scene);
                }
                if (!EditorSceneManager.SaveScene(scene))
                {
                    return UpdateResult(result, "error", "save_failed", "Unity did not save the scene.", scene);
                }
                bool targetStillMatches = File.Exists(absolutePath) && File.ReadAllBytes(absolutePath).SequenceEqual(candidateBytes);
                bool nowClean = !scene.isDirty;
                if (!targetStillMatches || !nowClean)
                    return UpdateResult(result, "error", "save_postcondition_failed", "Unity reported a save, but the target bytes or dirty state did not satisfy the expected postcondition.", scene);
                return UpdateResult(result, "saved", "saved_identical_candidate", "Scene was saved after serialized byte equality was proven.", scene);
            }
            catch (Exception exception)
            {
                return Result("error", scenePath, dirtyBefore, scene.IsValid() && scene.isLoaded && scene.isDirty,
                    "check_failed", exception.GetType().Name + ": " + Bound(exception.Message));
            }
            finally
            {
                if (!string.IsNullOrEmpty(tempDirectory))
                {
                    try { Directory.Delete(Path.GetFullPath(Path.Combine(Application.dataPath, "..", tempDirectory)), true); }
                    catch (Exception exception) { Debug.LogWarning("Scene dirty check could not clean its temporary directory: " + exception.Message); }
                }
            }
        }

        public static SceneDirtyCheckResult Blocked(string reason, string message)
        {
            return Result("blocked", string.Empty, false, false, reason, message);
        }

        private static Scene ResolveScene(string requestedPath)
        {
            if (string.IsNullOrWhiteSpace(requestedPath)) return SceneManager.GetActiveScene();
            string normalized = requestedPath.Replace('\\', '/');
            if (Path.IsPathRooted(normalized))
            {
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                string full = Path.GetFullPath(normalized);
                if (!full.StartsWith(projectRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return default;
                normalized = full.Substring(projectRoot.Length + 1).Replace('\\', '/');
            }
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene candidate = SceneManager.GetSceneAt(i);
                if (string.Equals(candidate.path.Replace('\\', '/'), normalized, StringComparison.OrdinalIgnoreCase)) return candidate;
            }
            return default;
        }

        private static string GetBlockedReason()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "The Editor is playing or changing play mode.";
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return "The Editor is compiling or importing assets.";
            return null;
        }

        private static string DetectFormat(byte[] first, byte[] second)
        {
            string firstFormat = DetectOneFormat(first), secondFormat = DetectOneFormat(second);
            if (firstFormat == "yaml" && secondFormat == "yaml") return "yaml";
            if (firstFormat == "binary" || secondFormat == "binary") return firstFormat == secondFormat ? "binary" : "mixed-text-binary";
            return firstFormat == secondFormat ? firstFormat : "mixed-text";
        }

        private static string DetectOneFormat(byte[] bytes)
        {
            if (!LooksLikeText(bytes)) return "binary";
            string text = System.Text.Encoding.UTF8.GetString(bytes);
            return text.TrimStart('\uFEFF', ' ', '\r', '\n', '\t').StartsWith("%YAML", StringComparison.Ordinal) ? "yaml" : "text";
        }

        private static bool LooksLikeText(byte[] bytes)
        {
            int limit = Math.Min(bytes.Length, 4096), controls = 0;
            for (int i = 0; i < limit; i++)
                if (bytes[i] == 0 || (bytes[i] < 9) || (bytes[i] > 13 && bytes[i] < 32)) controls++;
            return controls == 0;
        }

        private static string[] DescribeDifference(byte[] original, byte[] candidate, string format, out long? offset)
        {
            FirstDifference(original, candidate, out offset);
            if (format != "yaml")
                return new[] { "format=" + format, "size=" + original.LongLength + "->" + candidate.LongLength, "firstDifferingByteOffset=" + (offset.HasValue ? offset.Value.ToString() : "none") };

            string[] before = System.Text.Encoding.UTF8.GetString(original).Split('\n');
            string[] after = System.Text.Encoding.UTF8.GetString(candidate).Split('\n');
            Dictionary<string, string[]> beforeDocs = ParseYamlDocuments(before);
            Dictionary<string, string[]> afterDocs = ParseYamlDocuments(after);
            var output = new List<string>();
            foreach (string id in beforeDocs.Keys.Union(afterDocs.Keys).OrderBy(value => value, StringComparer.Ordinal))
            {
                bool hadBefore = beforeDocs.TryGetValue(id, out string[] oldLines);
                bool hasAfter = afterDocs.TryGetValue(id, out string[] newLines);
                string kind = !hadBefore ? "added" : !hasAfter ? "removed" : oldLines.SequenceEqual(newLines) ? null : "modified";
                if (kind == null) continue;
                int firstLine = FirstChangedLine(oldLines, newLines);
                string oldSnippet = hadBefore && firstLine < oldLines.Length ? oldLines[firstLine] : "<none>";
                string newSnippet = hasAfter && firstLine < newLines.Length ? newLines[firstLine] : "<none>";
                output.Add(Bound(kind + " fileID=" + id + " firstChangedLine=" + (firstLine + 1) + " old=" + Snippet(oldSnippet) + " new=" + Snippet(newSnippet)));
                if (output.Count >= MaxDifferences - 1) break;
            }
            if (output.Count == 0)
            {
                bool reordered = !ExtractYamlIds(before).SequenceEqual(ExtractYamlIds(after));
                output.Add(reordered
                    ? "YAML documents have the same content but are ordered differently."
                    : "YAML document content is unchanged; BOM, line endings, or other serialization formatting differs.");
                output.Add("firstDifferingByteOffset=" + (offset.HasValue ? offset.Value.ToString() : "none"));
            }
            return output.Take(MaxDifferences).Select(Bound).ToArray();
        }

        private static Dictionary<string, string[]> ParseYamlDocuments(string[] lines)
        {
            var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
            string currentId = null;
            var currentLines = new List<string>();
            foreach (string line in lines)
            {
                Match match = Regex.Match(line, "^--- !u!\\S+ &([^ \\r]+)");
                if (match.Success)
                {
                    if (currentId != null) result[currentId] = currentLines.ToArray();
                    currentId = match.Groups[1].Value;
                    currentLines = new List<string> { line.TrimEnd('\r') };
                }
                else if (currentId != null) currentLines.Add(line.TrimEnd('\r'));
            }
            if (currentId != null) result[currentId] = currentLines.ToArray();
            return result;
        }

        private static string[] ExtractYamlIds(string[] lines)
        {
            return lines.Select(line => Regex.Match(line, "^--- !u!\\S+ &([^ \\r]+)", RegexOptions.None))
                .Where(match => match.Success).Select(match => match.Groups[1].Value).ToArray();
        }

        private static int FirstChangedLine(string[] first, string[] second)
        {
            if (first == null) return 0;
            if (second == null) return 0;
            int limit = Math.Min(first.Length, second.Length), index = 0;
            while (index < limit && first[index] == second[index]) index++;
            return index;
        }

        private static void FirstDifference(byte[] first, byte[] second, out long? offset)
        {
            int index = 0, limit = Math.Min(first.Length, second.Length);
            while (index < limit && first[index] == second[index]) index++;
            offset = index == limit && first.Length == second.Length ? (long?)null : index;
        }

        private static SceneDirtyCheckResult Result(string status, string path, bool before, bool after, string reason, string message)
        {
            return new SceneDirtyCheckResult { status = status, scenePath = path ?? string.Empty, dirtyBefore = before,
                dirtyAfter = after, reason = reason, message = Bound(message), differences = Array.Empty<string>() };
        }

        private static SceneDirtyCheckResult UpdateResult(SceneDirtyCheckResult result, string status, string reason, string message, Scene scene)
        {
            result.status = status;
            result.reason = reason;
            result.message = Bound(message);
            result.dirtyAfter = scene.IsValid() && scene.isLoaded && scene.isDirty;
            return result;
        }

        private static string Snippet(string text)
        {
            text = (text ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ');
            return text.Length <= 48 ? text : text.Substring(0, 45) + "…";
        }

        private static string Bound(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            text = text.Replace('\r', ' ').Replace('\n', ' ');
            return text.Length <= MaxLineLength ? text : text.Substring(0, MaxLineLength) + "…";
        }
    }
}
