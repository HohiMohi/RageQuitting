using System;
using System.Collections;
using System.Reflection;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RageQuitting.Tests.Editor
{
    public sealed class FootstepAudioRuleTests
    {
        private int stepCount;
        private bool lastStepWasSprinting;
        [Test]
        public void SurfaceProfile_SkipsPreviousClipWhenAnotherIsAvailable()
        {
            Type profileType = FindRuntimeType("FootstepSurfaceProfile");
            ScriptableObject profile = ScriptableObject.CreateInstance(profileType);
            AudioClip first = AudioClip.Create("first", 8, 1, 8000, false);
            AudioClip second = AudioClip.Create("second", 8, 1, 8000, false);
            try
            {
                IList clips = CreateClipList(profileType);
                clips.Add(first);
                clips.Add(second);
                SetPrivateField(profileType, profile, "clips", clips);
                AudioClip chosen = (AudioClip)profileType.GetMethod("ChooseClip").Invoke(profile, new object[] { first, 0 });
                Assert.That(chosen, Is.SameAs(second));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(profile);
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
            }
        }

        [Test]
        public void SurfaceProfile_AllowsSingleClipPoolToRepeat()
        {
            Type profileType = FindRuntimeType("FootstepSurfaceProfile");
            ScriptableObject profile = ScriptableObject.CreateInstance(profileType);
            AudioClip clip = AudioClip.Create("only", 8, 1, 8000, false);
            try
            {
                IList clips = CreateClipList(profileType);
                clips.Add(clip);
                SetPrivateField(profileType, profile, "clips", clips);
                AudioClip chosen = (AudioClip)profileType.GetMethod("ChooseClip").Invoke(profile, new object[] { clip, 0 });
                Assert.That(chosen, Is.SameAs(clip));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(profile);
                UnityEngine.Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void MudPacing_UsesOneOfThreeForLowAmountAndEveryStepAboveHalf()
        {
            Type audioType = FindRuntimeType("PlayerFootstepAudio");
            MethodInfo pacing = audioType.GetMethod("TryAcceptMudStep", BindingFlags.Public | BindingFlags.Static);
            object[] args = { 0.25f, 0.5f, 3, 0 };
            Assert.That((bool)pacing.Invoke(null, args), Is.False);
            args = new object[] { 0.25f, 0.5f, 3, args[3] };
            Assert.That((bool)pacing.Invoke(null, args), Is.False);
            args = new object[] { 0.25f, 0.5f, 3, args[3] };
            Assert.That((bool)pacing.Invoke(null, args), Is.True);
            args = new object[] { 0.75f, 0.5f, 3, args[3] };
            Assert.That((bool)pacing.Invoke(null, args), Is.True);
        }

        [Test]
        public void MudPacing_ResetsOnCleanAndHalfThresholdIsInclusive()
        {
            Type audioType = FindRuntimeType("PlayerFootstepAudio");
            MethodInfo pacing = audioType.GetMethod("TryAcceptMudStep", BindingFlags.Public | BindingFlags.Static);
            object[] low = { 0.3f, 0.5f, 3, 2 };
            Assert.That((bool)pacing.Invoke(null, low), Is.True);
            object[] clean = { 0f, 0.5f, 3, 2 };
            Assert.That((bool)pacing.Invoke(null, clean), Is.False);
            Assert.That(clean[3], Is.EqualTo(0));
            object[] half = { 0.5f, 0.5f, 3, 2 };
            Assert.That((bool)pacing.Invoke(null, half), Is.True);
            Assert.That(half[3], Is.EqualTo(0));
        }

        [Test]
        public void GeneratedSettings_ResolveRoadSoilWoodAndFallback()
        {
            const string settingsPath = "Assets/ScriptableObjectAssets/New/FootstepAudio/PlayerFootstepAudioSettings.asset";
            Type settingsType = FindRuntimeType("FootstepAudioSettings");
            Type overrideType = FindRuntimeType("FootstepSurfaceOverride");
            UnityEngine.Object settings = AssetDatabase.LoadAssetAtPath(settingsPath, settingsType);
            UnityEngine.Object roadProfile = AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/FootstepAudio/RoadFootsteps.asset", FindRuntimeType("FootstepSurfaceProfile"));
            UnityEngine.Object soilProfile = AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/FootstepAudio/SoilFootsteps.asset", FindRuntimeType("FootstepSurfaceProfile"));
            UnityEngine.Object woodProfile = AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/FootstepAudio/WoodFootsteps.asset", FindRuntimeType("FootstepSurfaceProfile"));
            Assert.That(settings, Is.Not.Null);
            Assert.That(roadProfile, Is.Not.Null);
            Assert.That(soilProfile, Is.Not.Null);
            Assert.That(woodProfile, Is.Not.Null);

            TerrainLayer roadLayer = AssetDatabase.LoadAssetAtPath<TerrainLayer>("Assets/Experiments/TutorialTerrainStage02/TutorialTerrain_Road.terrainlayer");
            TerrainLayer soilLayer = AssetDatabase.LoadAssetAtPath<TerrainLayer>("Assets/Experiments/TutorialTerrainStage02/TutorialTerrain_Soil.terrainlayer");
            TerrainData data = new TerrainData { alphamapResolution = 16, terrainLayers = new[] { roadLayer, soilLayer } };
            GameObject terrainObject = new GameObject("Footstep profile resolver test terrain");
            GameObject woodObject = new GameObject("Footstep profile resolver test wood");
            try
            {
                TerrainCollider terrainCollider = terrainObject.AddComponent<TerrainCollider>();
                terrainCollider.terrainData = data;
                MethodInfo resolve = settingsType.GetMethod("Resolve");
                float[,,] weights = new float[16, 16, 2];
                for (int z = 0; z < 16; z++) for (int x = 0; x < 16; x++) weights[z, x, 0] = 1f;
                data.SetAlphamaps(0, 0, weights);
                Assert.That(resolve.Invoke(settings, new object[] { terrainCollider, Vector3.zero }), Is.SameAs(roadProfile));

                weights = new float[16, 16, 2];
                for (int z = 0; z < 16; z++) for (int x = 0; x < 16; x++) weights[z, x, 1] = 1f;
                data.SetAlphamaps(0, 0, weights);
                Assert.That(resolve.Invoke(settings, new object[] { terrainCollider, Vector3.zero }), Is.SameAs(soilProfile));

                BoxCollider woodCollider = woodObject.AddComponent<BoxCollider>();
                Component surfaceOverride = woodObject.AddComponent(overrideType);
                SetPrivateField(overrideType, surfaceOverride, "profile", woodProfile);
                Assert.That(resolve.Invoke(settings, new object[] { woodCollider, Vector3.zero }), Is.SameAs(woodProfile));

                GameObject fallbackObject = new GameObject("Footstep fallback collider");
                try
                {
                    Collider fallbackCollider = fallbackObject.AddComponent<BoxCollider>();
                    Assert.That(resolve.Invoke(settings, new object[] { fallbackCollider, Vector3.zero }), Is.SameAs(soilProfile));
                }
                finally { UnityEngine.Object.DestroyImmediate(fallbackObject); }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(terrainObject);
                UnityEngine.Object.DestroyImmediate(woodObject);
                UnityEngine.Object.DestroyImmediate(data);
            }
        }

        [Test]
        public void GeneratedSettings_ResolveWaterOnlyForWadingSupportInsideWaterBelowSurface()
        {
            const string settingsPath = "Assets/ScriptableObjectAssets/New/FootstepAudio/PlayerFootstepAudioSettings.asset";
            Type settingsType = FindRuntimeType("FootstepAudioSettings");
            UnityEngine.Object settings = AssetDatabase.LoadAssetAtPath(settingsPath, settingsType);
            object waterProfile = settingsType.GetProperty("Water").GetValue(settings);
            object soilProfile = settingsType.GetProperty("Soil").GetValue(settings);
            Assert.That(waterProfile, Is.Not.Null);
            Assert.That(settingsType.GetProperty("LooseSoil").GetValue(settings), Is.Not.Null);

            GameObject bodyObject = new GameObject("Footstep water resolver test body");
            GameObject supportObject = new GameObject("Footstep water resolver support");
            try
            {
                BoxCollider volume = bodyObject.AddComponent<BoxCollider>();
                volume.center = new Vector3(0f, -2.5f, 0f);
                volume.size = new Vector3(10f, 5f, 10f);
                Component body = bodyObject.AddComponent(FindRuntimeType("WaterBody"));
                SetPrivateField(body.GetType(), body, "gameplayVolume", volume);
                body.GetType().GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(body, null);
                Collider support = supportObject.AddComponent<BoxCollider>();
                MethodInfo resolve = settingsType.GetMethod("ResolveStep");
                Type waterStateType = FindRuntimeType("WaterExposureState");
                object wading = Enum.ToObject(waterStateType, 1);
                object unsafeState = Enum.ToObject(waterStateType, 2);

                Assert.That(resolve.Invoke(settings, new object[] { support, new Vector3(0f, -1f, 0f), wading }), Is.SameAs(waterProfile));
                Assert.That(resolve.Invoke(settings, new object[] { support, new Vector3(0f, -1f, 0f), unsafeState }), Is.SameAs(soilProfile));
                Assert.That(resolve.Invoke(settings, new object[] { support, new Vector3(0f, 0.1f, 0f), wading }), Is.SameAs(soilProfile), "support above the water surface keeps its authored base surface");
                Assert.That(resolve.Invoke(settings, new object[] { support, new Vector3(20f, -1f, 0f), wading }), Is.SameAs(soilProfile), "support outside the active water body uses fallback soil");
                Assert.That(resolve.Invoke(settings, new object[] { null, new Vector3(0f, -1f, 0f), wading }), Is.SameAs(soilProfile), "water needs a confirmed support collider");

                bodyObject.SetActive(false);
                body.GetType().GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(body, null);
                Assert.That(resolve.Invoke(settings, new object[] { support, new Vector3(0f, -1f, 0f), wading }), Is.SameAs(soilProfile), "disabled water bodies do not override the support surface");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bodyObject);
                UnityEngine.Object.DestroyImmediate(supportObject);
            }
        }

        [Test]
        public void GeneratedSettings_UseLooseSoilOnlyForActiveImmersedSupportCells()
        {
            const string stage02Path = "Assets/Experiments/TutorialTerrainStage02/Scenes/TutorialTerrainStage02.unity";
            Type settingsType = FindRuntimeType("FootstepAudioSettings");
            UnityEngine.Object settings = AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/FootstepAudio/PlayerFootstepAudioSettings.asset", settingsType);
            object looseSoilProfile = settingsType.GetProperty("LooseSoil").GetValue(settings);
            object waterProfile = settingsType.GetProperty("Water").GetValue(settings);
            object soilProfile = settingsType.GetProperty("Soil").GetValue(settings);
            Scene stage = EditorSceneManager.OpenPreviewScene(stage02Path);
            Component field = null;
            GameObject waterObject = null;
            try
            {
                Type volumeType = FindRuntimeType("FoundationExcavationVolume");
                Component volume = Resources.FindObjectsOfTypeAll(volumeType).Cast<Component>().First(c => c.gameObject.scene == stage);
                field = (Component)volumeType.GetProperty("LooseSoilField").GetValue(volume);
                Collider support = (Collider)new SerializedObject(volume).FindProperty("soilSupportCollider").objectReferenceValue;
                Assert.That(field, Is.Not.Null);
                Assert.That(support, Is.Not.Null);
                Type fieldType = field.GetType();
                fieldType.GetMethod("Initialize").Invoke(field, new object[] { 6.5f, 4f, 0.2f, 0.4f, 0.4f, 6f });
                fieldType.GetMethod("SetSurfaceState").Invoke(field, new object[] { true, null });
                fieldType.GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(field, null);
                Vector3 immersedPoint = field.transform.TransformPoint(new Vector3(0f, 0.1f, 0f));
                MethodInfo resolve = settingsType.GetMethod("ResolveStep");
                object noWater = Enum.ToObject(FindRuntimeType("WaterExposureState"), 0);
                Assert.That(resolve.Invoke(settings, new object[] { support, immersedPoint, noWater }), Is.SameAs(looseSoilProfile));

                waterObject = new GameObject("Footstep water over loose soil test body");
                waterObject.transform.position = immersedPoint + Vector3.up * 0.3f;
                BoxCollider waterVolume = waterObject.AddComponent<BoxCollider>();
                waterVolume.center = Vector3.down * 0.2f;
                waterVolume.size = new Vector3(2f, 1f, 2f);
                Component body = waterObject.AddComponent(FindRuntimeType("WaterBody"));
                SetPrivateField(body.GetType(), body, "gameplayVolume", waterVolume);
                body.GetType().GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(body, null);
                object wading = Enum.ToObject(FindRuntimeType("WaterExposureState"), 1);
                Assert.That(resolve.Invoke(settings, new object[] { support, immersedPoint, wading }), Is.SameAs(waterProfile), "wading water replaces loose soil when the confirmed point is submerged");
                waterObject.SetActive(false);
                body.GetType().GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(body, null);

                fieldType.GetMethod("Clear").Invoke(field, null);
                Assert.That(resolve.Invoke(settings, new object[] { support, immersedPoint, noWater }), Is.SameAs(soilProfile), "a cleared cell falls back to the original support profile");

                fieldType.GetMethod("ResetToInitial").Invoke(field, null);
                field.gameObject.SetActive(false);
                Assert.That(resolve.Invoke(settings, new object[] { support, immersedPoint, noWater }), Is.SameAs(soilProfile), "a disabled loose-soil field does not override the support surface");
            }
            finally
            {
                if (waterObject != null) UnityEngine.Object.DestroyImmediate(waterObject);
                if (field != null && field.gameObject != null) field.gameObject.SetActive(false);
                if (stage.IsValid() && stage.isLoaded) EditorSceneManager.ClosePreviewScene(stage);
            }
        }

        [Test]
        public void GeneratedSettings_HaveMonotonicMudGainAndImportedMarkers()
        {
            Type settingsType = FindRuntimeType("FootstepAudioSettings");
            UnityEngine.Object settings = AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/FootstepAudio/PlayerFootstepAudioSettings.asset", settingsType);
            MethodInfo gain = settingsType.GetMethod("GetMudGain");
            float previous = -1f;
            foreach (float amount in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
            {
                float current = (float)gain.Invoke(settings, new object[] { amount });
                Assert.That(current, Is.GreaterThanOrEqualTo(previous));
                previous = current;
            }

            foreach (string path in new[]
            {
                "Assets/StarterAssets/ThirdPersonController/Character/Animations/Locomotion--Walk_N.anim.fbx",
                "Assets/StarterAssets/ThirdPersonController/Character/Animations/Locomotion--Run_N.anim.fbx",
                "Assets/StarterAssets/ThirdPersonController/Character/Animations/Locomotion--Run_S.anim.fbx"
            })
            {
                AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().First(c => !c.name.Contains("Land"));
                AnimationEvent[] events = AnimationUtility.GetAnimationEvents(clip);
                Assert.That(events.Count(e => e.functionName == "OnFootstep" && e.intParameter == 1), Is.GreaterThanOrEqualTo(1), path + " left marker");
                Assert.That(events.Count(e => e.functionName == "OnFootstep" && e.intParameter == 2), Is.GreaterThanOrEqualTo(1), path + " right marker");
                Assert.That(events.Where(e => e.functionName == "OnFootstep").All(e => e.time > 0f && e.time < clip.length), Is.True, path + " marker times");
            }
        }

        [Test]
        public void FirstPersonStrideGate_RequiresBelowAndHonorsLandingAndForcedPlacementReset()
        {
            Type controllerType = FindRuntimeType("StarterAssets.FirstPersonController");
            GameObject player = new GameObject("Footstep stride gate test player");
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            stepCount = 0;
            Delegate handler = null;
            try
            {
                floor.name = "Footstep stride gate test floor";
                floor.transform.position = new Vector3(0f, -0.5f, 0f);
                floor.transform.localScale = new Vector3(10f, 1f, 10f);
                player.AddComponent<CharacterController>();
                Component controller = player.AddComponent(controllerType);
                controllerType.GetField("Grounded").SetValue(controller, true);
                controllerType.GetField("GroundLayers").SetValue(controller, (LayerMask)(~0));
                FieldInfo velocity = controllerType.GetField("_horizontalVelocity", BindingFlags.Instance | BindingFlags.NonPublic);
                velocity.SetValue(controller, Vector3.forward * 2f);
                EventInfo onFootstep = controllerType.GetEvent("OnFootstep");
                handler = Delegate.CreateDelegate(onFootstep.EventHandlerType, this, GetType().GetMethod(nameof(CountFootstep), BindingFlags.Instance | BindingFlags.NonPublic));
                onFootstep.AddEventHandler(controller, handler);
                Physics.SyncTransforms();
                MethodInfo update = controllerType.GetMethod("UpdateFootsteps", BindingFlags.Instance | BindingFlags.NonPublic);
                update.Invoke(controller, new object[] { Vector3.zero, new Vector3(0.8f, 0f, 0f), (CollisionFlags)4, false });
                Assert.That(stepCount, Is.EqualTo(1));
                update.Invoke(controller, new object[] { Vector3.zero, Vector3.forward, CollisionFlags.Sides, false });
                update.Invoke(controller, new object[] { Vector3.zero, Vector3.forward, CollisionFlags.Below, true });
                Assert.That(stepCount, Is.EqualTo(1));

                FieldInfo accumulator = controllerType.GetField("_footstepDistanceAccumulator", BindingFlags.Instance | BindingFlags.NonPublic);
                accumulator.SetValue(controller, 0.7f);
                controllerType.GetMethod("ResetMovementAfterForcedPlacement").Invoke(controller, null);
                Assert.That(accumulator.GetValue(controller), Is.EqualTo(0f));
            }
            finally
            {
                if (handler != null) controllerType.GetEvent("OnFootstep").RemoveEventHandler(player.GetComponent(controllerType), handler);
                UnityEngine.Object.DestroyImmediate(player);
                UnityEngine.Object.DestroyImmediate(floor);
            }
        }

        [Test]
        public void SharedCarryFootstepGate_UsesMeasuredPlanarMotionAndPostMoveSupport()
        {
            Type controllerType = FindRuntimeType("StarterAssets.FirstPersonController");
            GameObject player = new GameObject("Shared-carry footstep gate test player");
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Delegate handler = null;
            stepCount = 0;
            try
            {
                floor.transform.position = new Vector3(0f, -0.5f, 0f);
                floor.transform.localScale = new Vector3(10f, 1f, 10f);
                Component controller = player.AddComponent(controllerType);
                controllerType.GetField("Grounded").SetValue(controller, false);
                controllerType.GetField("GroundLayers").SetValue(controller, (LayerMask)(~0));
                EventInfo onFootstep = controllerType.GetEvent("OnFootstep");
                handler = Delegate.CreateDelegate(onFootstep.EventHandlerType, this,
                    GetType().GetMethod(nameof(CountFootstep), BindingFlags.Instance | BindingFlags.NonPublic));
                onFootstep.AddEventHandler(controller, handler);
                Physics.SyncTransforms();
                MethodInfo update = controllerType.GetMethod("UpdateFootstepsFromMove", BindingFlags.Instance | BindingFlags.NonPublic);

                update.Invoke(controller, new object[] { Vector3.zero, new Vector3(0.8f, 0f, 0f), CollisionFlags.Below, false, 1f, true, true });
                Assert.That(stepCount, Is.EqualTo(1), "a supported post-Move delta counts without relying on Grounded or horizontal velocity");
                Assert.That(lastStepWasSprinting, Is.False, "shared carry uses walk stride markers");

                FieldInfo accumulator = controllerType.GetField("_footstepDistanceAccumulator", BindingFlags.Instance | BindingFlags.NonPublic);
                accumulator.SetValue(controller, 0.6f);
                update.Invoke(controller, new object[] { Vector3.zero, new Vector3(0.8f, 0f, 0f), CollisionFlags.Sides, false, 1f, true, true });
                Assert.That(accumulator.GetValue(controller), Is.EqualTo(0f), "loss of actual post-Move support clears carry travel");
                update.Invoke(controller, new object[] { Vector3.zero, new Vector3(0.8f, 0f, 0f), CollisionFlags.Below, false, 0.1f, true, true });
                Assert.That(stepCount, Is.EqualTo(1), "stopped or input-free sub-threshold motion cannot dispatch");
            }
            finally
            {
                if (handler != null) controllerType.GetEvent("OnFootstep").RemoveEventHandler(player.GetComponent(controllerType), handler);
                UnityEngine.Object.DestroyImmediate(player);
                UnityEngine.Object.DestroyImmediate(floor);
            }
        }

        [Test]
        public void RemoteCarryClipSelection_PrefersMarkedWalkRunClipsOverIdle()
        {
            Type audioType = FindRuntimeType("PlayerFootstepAudio");
            MethodInfo candidate = audioType.GetMethod("IsClipCandidate", BindingFlags.Static | BindingFlags.NonPublic);
            AnimationClip idle = new AnimationClip { name = "Idle" };
            AnimationClip walk = new AnimationClip { name = "Walk_Back" };
            try
            {
                AnimationUtility.SetAnimationEvents(walk, new[] { new AnimationEvent { time = 0.1f, functionName = "OnFootstep", intParameter = 1 } });
                Assert.That((bool)candidate.Invoke(null, new object[] { idle, false }), Is.True, "ordinary dominant selection is unaffected");
                Assert.That((bool)candidate.Invoke(null, new object[] { idle, true }), Is.False, "idle cannot suppress a moving shared-carry footstep clip");
                Assert.That((bool)candidate.Invoke(null, new object[] { walk, true }), Is.True, "marked backwards locomotion remains eligible");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(idle);
                UnityEngine.Object.DestroyImmediate(walk);
            }
        }

        [Test]
        public void OwnerFootsteps_PlayEveryOtherValidEventAndResetOnDisable()
        {
            Type audioType = FindRuntimeType("PlayerFootstepAudio");
            Type controllerType = FindRuntimeType("StarterAssets.FirstPersonController");
            Type eventArgsType = controllerType.GetNestedType("FootstepEventArgs");
            UnityEngine.Object settings = AssetDatabase.LoadAssetAtPath("Assets/ScriptableObjectAssets/New/FootstepAudio/PlayerFootstepAudioSettings.asset", FindRuntimeType("FootstepAudioSettings"));
            GameObject player = new GameObject("Owner footstep cadence test player");
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                floor.transform.position = new Vector3(0f, -0.5f, 0f);
                floor.transform.localScale = new Vector3(10f, 1f, 10f);
                Collider ground = floor.GetComponent<Collider>();
                AudioSource source = player.AddComponent<AudioSource>();
                Behaviour audio = (Behaviour)player.AddComponent(audioType);
                SetPrivateField(audioType, audio, "settings", settings);
                SetPrivateField(audioType, audio, "ownerAudioSource", source);
                MethodInfo callback = audioType.GetMethod("HandleOwnerFootstep", BindingFlags.Instance | BindingFlags.NonPublic);
                FieldInfo lastSurfaceClip = audioType.GetField("lastSurfaceClip", BindingFlags.Instance | BindingFlags.NonPublic);
                object args = Activator.CreateInstance(eventArgsType);
                eventArgsType.GetField("GroundCollider").SetValue(args, ground);
                eventArgsType.GetField("Position").SetValue(args, Vector3.zero);

                callback.Invoke(audio, new[] { null, args });
                AudioClip first = (AudioClip)lastSurfaceClip.GetValue(audio);
                Assert.That(first, Is.Not.Null, "the first valid owner event should play");

                callback.Invoke(audio, new[] { null, args });
                Assert.That(lastSurfaceClip.GetValue(audio), Is.SameAs(first), "the second valid event should be skipped");

                callback.Invoke(audio, new[] { null, args });
                AudioClip third = (AudioClip)lastSurfaceClip.GetValue(audio);
                Assert.That(third, Is.Not.Null.And.Not.SameAs(first), "the third valid event should play a different profile clip");

                Assert.That((bool)audioType.GetField("skipNextOwnerFootstep", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(audio), Is.True);
                audioType.GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(audio, null);
                Assert.That((bool)audioType.GetField("skipNextOwnerFootstep", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(audio), Is.False, "re-enable should begin a fresh local cadence");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(player);
                UnityEngine.Object.DestroyImmediate(floor);
            }
        }

        private void CountFootstep(object sender, EventArgs e)
        {
            stepCount++;
            FieldInfo sprinting = e.GetType().GetField("IsSprinting");
            lastStepWasSprinting = sprinting != null && (bool)sprinting.GetValue(e);
        }

        private static Type FindRuntimeType(string name)
        {
            Type type = Type.GetType(name + ", Assembly-CSharp");
            Assert.That(type, Is.Not.Null, "Could not find runtime type " + name);
            return type;
        }

        private static IList CreateClipList(Type profileType)
        {
            FieldInfo field = profileType.GetField("clips", BindingFlags.Instance | BindingFlags.NonPublic);
            Type listType = field.FieldType;
            return (IList)Activator.CreateInstance(listType);
        }

        private static void SetPrivateField(Type type, object target, string field, object value)
        {
            type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
        }
    }
}
