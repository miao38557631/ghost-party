using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>Adds one chosen MonoBehaviour to the root of each selected prefab asset.</summary>
public sealed class BatchAddScriptToPrefabs : EditorWindow
{
    const string MenuPath = "Tools/Ghost Party/Batch Add Script To Selected Prefabs";

    MonoScript script;

    [MenuItem(MenuPath)]
    static void Open()
    {
        GetWindow<BatchAddScriptToPrefabs>("Batch Add Script");
    }

    void OnSelectionChange() { Repaint(); }

    void OnGUI()
    {
        EditorGUILayout.LabelField("给选中的 Prefab 根物体批量挂脚本", EditorStyles.boldLabel);
        EditorGUILayout.Space();
        script = (MonoScript)EditorGUILayout.ObjectField("脚本", script, typeof(MonoScript), false);

        Type componentType = script != null ? script.GetClass() : null;
        bool validScript = componentType != null &&
            typeof(MonoBehaviour).IsAssignableFrom(componentType) &&
            !componentType.IsAbstract && !componentType.ContainsGenericParameters;
        if (script != null && !validScript)
            EditorGUILayout.HelpBox("请选择可挂载的 MonoBehaviour 脚本（不能是 Editor 脚本、抽象类或泛型类）。", MessageType.Warning);

        List<string> paths = SelectedPrefabPaths();
        EditorGUILayout.LabelField("Project 中选中的 Prefab", paths.Count.ToString());
        if (paths.Count == 0)
            EditorGUILayout.HelpBox("先在 Project 窗口选中一个或多个 .prefab 文件。", MessageType.Info);

        using (new EditorGUI.DisabledScope(!validScript || paths.Count == 0))
        {
            if (GUILayout.Button("一键挂到选中的 Prefab", GUILayout.Height(32)))
                AddToPrefabs(paths, componentType);
        }
    }

    static List<string> SelectedPrefabPaths()
    {
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (UnityEngine.Object selected in Selection.objects)
        {
            string path = AssetDatabase.GetAssetPath(selected);
            if (!string.IsNullOrEmpty(path) && path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) &&
                path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                unique.Add(path);
        }
        var paths = new List<string>(unique);
        paths.Sort(StringComparer.OrdinalIgnoreCase);
        return paths;
    }

    static void AddToPrefabs(List<string> paths, Type componentType)
    {
        int added = 0;
        int skipped = 0;
        int failed = 0;
        int batchingFixed = 0;
        try
        {
            for (int i = 0; i < paths.Count; i++)
            {
                string path = paths[i];
                EditorUtility.DisplayProgressBar("挂载脚本", path, (float)i / paths.Count);
                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(path);
                    if (root == null) throw new InvalidOperationException("无法加载 Prefab");
                    bool alreadyAttached = root.GetComponent(componentType) != null;
                    // An animated renderer cannot stay in a static batch. Keep Contribute GI for baked lighting.
                    int fixedThisPrefab = componentType == typeof(BeatShakeAndBounce)
                        ? ClearBatchingStatic(root) : 0;
                    if (alreadyAttached && fixedThisPrefab == 0)
                    {
                        skipped++;
                        continue;
                    }

                    if (!alreadyAttached) root.AddComponent(componentType);
                    if (PrefabUtility.SaveAsPrefabAsset(root, path) == null)
                        throw new InvalidOperationException("无法保存 Prefab");
                    batchingFixed += fixedThisPrefab;
                    if (alreadyAttached) skipped++;
                    else added++;
                }
                catch (Exception exception)
                {
                    failed++;
                    Debug.LogError("挂载 " + componentType.Name + " 失败：" + path + "\n" + exception);
                }
                finally
                {
                    if (root != null) PrefabUtility.UnloadPrefabContents(root);
                }
            }
        }
        finally { EditorUtility.ClearProgressBar(); }

        AssetDatabase.SaveAssets();
        string summary = "已挂载 " + added + " 个，已存在 " + skipped + " 个，失败 " + failed + " 个。" +
            (componentType == typeof(BeatShakeAndBounce) ? "\n已关闭 " + batchingFixed + " 个物体的静态合批。" : "");
        Debug.Log("批量挂脚本 " + componentType.Name + "：" + summary);
        EditorUtility.DisplayDialog("批量挂脚本", summary + (failed > 0 ? "\n详情见 Console。" : ""), "确定");
    }

    static int ClearBatchingStatic(GameObject root)
    {
        int changed = 0;
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(child.gameObject);
            if ((flags & StaticEditorFlags.BatchingStatic) == 0) continue;
            GameObjectUtility.SetStaticEditorFlags(child.gameObject, flags & ~StaticEditorFlags.BatchingStatic);
            changed++;
        }
        return changed;
    }
}
