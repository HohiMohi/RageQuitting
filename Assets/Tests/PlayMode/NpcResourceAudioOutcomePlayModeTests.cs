using System;
using System.Reflection;
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class NpcResourceAudioOutcomePlayModeTests
{
    private static readonly BindingFlags InstanceNonPublic = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void OfflineResourceAttackPlaysCueAtContactAndRejectsUnsupportedTool()
    {
        Type resourceType = Type.GetType("BaseResourceNew, Assembly-CSharp");
        Type attackType = Type.GetType("NPCAttackController, Assembly-CSharp");
        Type emitterType = Type.GetType("NPCAudioEmitter, Assembly-CSharp");
        Type toolType = Type.GetType("EquippableItemType, Assembly-CSharp");
        GameObject prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/New/Resources/WoodenLogResource_prefab.prefab");
        ScriptableObject profile = UnityEditor.AssetDatabase.LoadAssetAtPath<ScriptableObject>(
            "Assets/ScriptableObjectAssets/New/NPC/BeaverScoutAudioProfile.asset");
        Vector3 offset = new Vector3(600f, 20f, 600f);
        GameObject attacker = new GameObject("NPC resource audio attack test");
        GameObject resource = null;
        GameObject ordinaryCue = null;
        try
        {
            attacker.transform.SetPositionAndRotation(offset + Vector3.back * 2f, Quaternion.identity);
            Component emitter = attacker.AddComponent(emitterType);
            SetField(emitter, "profile", profile);
            Component attack = attacker.AddComponent(attackType);
            SetField(attack, "attackDamage", 10f);
            SetField(attack, "attackRange", 4f);
            SetField(attack, "attackAngle", 360f);
            SetField(attack, "requireLineOfSight", false);

            resource = UnityEngine.Object.Instantiate(prefab, offset, Quaternion.identity);
            Component resourceComponent = resource.GetComponent(resourceType);
            Collider collider = resource.GetComponentInChildren<Collider>();
            Vector3 origin = attacker.transform.position + Vector3.up * 0.6f;
            Vector3 contact = collider.ClosestPoint(origin);
            object axe = Enum.Parse(toolType, "Axe");
            MethodInfo start = attackType.GetMethod("StartResourceAttack");
            MethodInfo apply = attackType.GetMethod("PerformResourceAttackImmediate", InstanceNonPublic);
            Assert.That((bool)start.Invoke(attack, new[] { resourceComponent, axe }), Is.True);
            apply.Invoke(attack, null);
            ordinaryCue = GameObject.Find("NPC Audio ResourceHit");
            Assert.That(ordinaryCue, Is.Not.Null, "A confirmed durability change plays the ordinary cue.");
            Assert.That(Vector3.Distance(ordinaryCue.transform.position, contact), Is.LessThan(0.01f));

            object invalidTool = Enum.Parse(toolType, "Crowbar");
            Assert.That((bool)start.Invoke(attack, new[] { resourceComponent, invalidTool }), Is.False);
            Assert.That(GameObject.Find("NPC Audio ResourceDestroy"), Is.Null,
                "A rejected resource attack must not play the destroying cue.");
        }
        finally
        {
            if (ordinaryCue != null) UnityEngine.Object.DestroyImmediate(ordinaryCue);
            if (resource != null) UnityEngine.Object.DestroyImmediate(resource);
            UnityEngine.Object.DestroyImmediate(attacker);
        }
    }

    [UnityTest]
    public IEnumerator OfflineNpcDamageReportsOnlyRealDurabilityChangesAndDistinguishesTerminalHit()
    {
        GameObject prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/New/Resources/WoodenLogResource_prefab.prefab");
        Assert.That(prefab, Is.Not.Null, "Wooden log test prefab must be available.");
        ScriptableObject sourceDefinition = UnityEditor.AssetDatabase.LoadAssetAtPath<ScriptableObject>(
            "Assets/ScriptableObjectAssets/New/BaseResourceSO/WoodenLog.asset");
        Assert.That(sourceDefinition, Is.Not.Null, "Wooden log resource definition must be available.");
        ScriptableObject isolatedDefinition = UnityEngine.Object.Instantiate(sourceDefinition);
        GameObject resource = UnityEngine.Object.Instantiate(prefab);
        resource.name = "NPC resource audio outcome test log";
        try
        {
            SerializedObject definition = new SerializedObject(isolatedDefinition);
            SerializedProperty recipes = definition.FindProperty("baseResourceDestructionRecipeArray");
            bool isolatedAxeRecipeFound = false;
            for (int i = 0; i < recipes.arraySize; i++)
            {
                SerializedProperty recipe = recipes.GetArrayElementAtIndex(i);
                if (recipe.FindPropertyRelative("neededEquippableItemType").enumValueIndex != 0) continue;
                recipe.FindPropertyRelative("finalProductBaseResourceSO").objectReferenceValue = null;
                recipe.FindPropertyRelative("products").arraySize = 0;
                isolatedAxeRecipeFound = true;
            }
            Assert.That(isolatedAxeRecipeFound, Is.True, "The cloned definition keeps an Axe recipe with no output products.");
            definition.ApplyModifiedPropertiesWithoutUndo();

            yield return null;
            Type resourceType = Type.GetType("BaseResourceNew, Assembly-CSharp");
            Assert.That(resourceType, Is.Not.Null);
            object component = resource.GetComponent(resourceType);
            SetField(component, "baseResourceSO", isolatedDefinition);
            MethodInfo apply = resourceType.GetMethod("TryDamageFromNpcWithOutcome", InstanceNonPublic);
            Assert.That(component, Is.Not.Null);
            Assert.That(apply, Is.Not.Null);
            object tool = Enum.Parse(Type.GetType("EquippableItemType, Assembly-CSharp"), "Axe");
            object[] args = { tool, 10f, false };
            Assert.That((bool)apply.Invoke(component, args), Is.True, "A successful hit must report a real durability change.");
            Assert.That((bool)args[2], Is.False, "A nonterminal hit must select the ordinary wooden smack cue.");

            args = new object[] { tool, 0f, false };
            Assert.That((bool)apply.Invoke(component, args), Is.False, "A zero-damage hit must not be accepted.");
            Assert.That((bool)args[2], Is.False);

            args = new object[] { Enum.Parse(Type.GetType("EquippableItemType, Assembly-CSharp"), "Crowbar"), 10f, false };
            Assert.That((bool)apply.Invoke(component, args), Is.False, "An unsupported tool must not produce an outcome or cue.");
            Assert.That((bool)args[2], Is.False);

            args = new object[] { tool, 1000f, false };
            Assert.That((bool)apply.Invoke(component, args), Is.True, "A destroying hit must report a real durability change.");
            Assert.That((bool)args[2], Is.True, "The terminal hit must select the distinct crack cue.");
            yield return null;
            Assert.That(resource == null, Is.True, "Offline destruction should remove the resource after outcome capture.");
        }
        finally
        {
            if (resource != null) UnityEngine.Object.Destroy(resource);
            if (isolatedDefinition != null) UnityEngine.Object.DestroyImmediate(isolatedDefinition);
        }
    }

    [Test]
    public void BeaverProfileHasDistinctOrdinaryAndDestroyingResourceCues()
    {
        Type profileType = Type.GetType("NPCAudioProfile, Assembly-CSharp");
        Type cueType = Type.GetType("NPCAudioCue, Assembly-CSharp");
        ScriptableObject profile = UnityEditor.AssetDatabase.LoadAssetAtPath<ScriptableObject>(
            "Assets/ScriptableObjectAssets/New/NPC/BeaverScoutAudioProfile.asset");
        Assert.That(profile, Is.Not.Null);
        MethodInfo choose = profileType.GetMethod("ChooseClipIndex");
        MethodInfo getClip = profileType.GetMethod("GetClip");
        object resourceHit = Enum.Parse(cueType, "ResourceHit");
        object resourceDestroy = Enum.Parse(cueType, "ResourceDestroy");
        Assert.That((int)choose.Invoke(profile, new object[] { resourceHit, 0, 0f }), Is.Zero);
        Assert.That((int)choose.Invoke(profile, new object[] { resourceDestroy, 0, 0f }), Is.Zero);
        AudioClip ordinary = (AudioClip)getClip.Invoke(profile, new object[] { resourceHit, 0 });
        AudioClip destroying = (AudioClip)getClip.Invoke(profile, new object[] { resourceDestroy, 0 });
        Assert.That(ordinary, Is.Not.Null);
        Assert.That(destroying, Is.Not.Null);
        Assert.That(destroying, Is.Not.SameAs(ordinary));
        Assert.That(destroying.length, Is.GreaterThan(ordinary.length));
    }

    private static void SetField(object target, string name, object value)
    {
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    }
}
