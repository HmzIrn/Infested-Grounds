using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace InfestedGrounds.Editor
{
    public static class URPShaderRepairTool
    {
        private const string LitShader = "Universal Render Pipeline/Lit";
        private const string TerrainLitShader = "Universal Render Pipeline/Terrain/Lit";
        private const string SkyboxShader = "Skybox/Cubemap";

        private static readonly Dictionary<string, string> ShaderMappings = new Dictionary<string, string>
        {
            { "Standard", LitShader },
            { "Standard (Specular setup)", LitShader },
            { "Unlit/Texture", "Universal Render Pipeline/Unlit" },
            { "Unlit/Color", "Universal Render Pipeline/Unlit" },
            { "Legacy Shaders/Particles/Additive", "Universal Render Pipeline/Particles/Unlit" },
            { "Legacy Shaders/Particles/Additive (Soft)", "Universal Render Pipeline/Particles/Unlit" },
            { "Legacy Shaders/Particles/Alpha Blended", "Universal Render Pipeline/Particles/Unlit" },
            { "Legacy Shaders/Particles/VertexLit Blended", "Universal Render Pipeline/Particles/Lit" },
            { "Particles/Standard Unlit", "Universal Render Pipeline/Particles/Unlit" },
            { "Particles/Standard Surface", "Universal Render Pipeline/Particles/Lit" },
            { "Autodesk Interactive", "Universal Render Pipeline/Autodesk Interactive/AutodeskInteractive" },
            { "Flooded_Grounds/PBR_TopBlend", LitShader },
            { "Flooded_Grounds/PBR_Water", LitShader },
            { "Flooded_Grounds/Triplanar_BumpSpec", LitShader },
            { "Flooded_Grounds/Skybox_Rotating", SkyboxShader }
        };

        [MenuItem("Tools/Infested Grounds/URP/Scan Materials")]
        public static void ScanMaterials()
        {
            var report = new List<string>();
            var repairable = 0;

            foreach (var guid in AssetDatabase.FindAssets("t:Material"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.StartsWith("Packages/"))
                    continue;

                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null || material.shader == null)
                    continue;

                if (ShaderMappings.ContainsKey(material.shader.name))
                {
                    repairable++;
                    report.Add($"REPAIRABLE: {path} [{material.shader.name}]");
                }
            }

            Debug.Log($"URP shader scan found {repairable} repairable material(s).\n{string.Join("\n", report)}");
        }

        [MenuItem("Tools/Infested Grounds/URP/Scan Terrains")]
        public static void ScanTerrains()
        {
            var report = new List<string>();
            foreach (var terrain in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            {
                var material = terrain.materialTemplate;
                var shaderName = material != null && material.shader != null ? material.shader.name : "NULL";
                var status = shaderName == TerrainLitShader ? "OK" : "REPAIRABLE";
                report.Add($"{status}: {terrain.name} [{shaderName}]");
            }

            Debug.Log($"URP terrain scan found {report.Count} terrain(s).\n{string.Join("\n", report)}");
        }

        [MenuItem("Tools/Infested Grounds/URP/Fix All Materials")]
        public static void FixAllMaterials()
        {
            var fixedCount = 0;
            var skippedCount = 0;

            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var guid in AssetDatabase.FindAssets("t:Material"))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (path.StartsWith("Packages/"))
                        continue;

                    var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (material == null || material.shader == null || !ShaderMappings.TryGetValue(material.shader.name, out var targetName))
                        continue;

                    var targetShader = Shader.Find(targetName);
                    if (targetShader == null)
                    {
                        skippedCount++;
                        Debug.LogWarning($"URP shader not found for {path}: {targetName}");
                        continue;
                    }

                    Undo.RecordObject(material, "Repair URP material shader");
                    var sourceShader = material.shader.name;
                    var mainTexture = GetTexture(material, "_MainTex");
                    var mainScale = GetTextureScale(material, "_MainTex");
                    var mainOffset = GetTextureOffset(material, "_MainTex");
                    var sourceColor = GetColor(material, "_Color", Color.white);
                    var normalTexture = GetTexture(material, sourceShader == "Flooded_Grounds/Triplanar_BumpSpec" ? "_BumpMap1" : "_BumpMap");
                    var metallicTexture = GetTexture(material, "_Spc");
                    var smoothness = material.HasProperty("_Smth") ? material.GetFloat("_Smth") : 0.5f;
                    var cutoff = material.HasProperty("_Cutoff") ? material.GetFloat("_Cutoff") : 0.5f;
                    var skyTexture = GetTexture(material, "_Tex");
                    var skyTint = GetColor(material, "_Tint", Color.gray);
                    var skyExposure = material.HasProperty("_Exposure") ? material.GetFloat("_Exposure") : 1f;

                    material.shader = targetShader;

                    if (targetName == SkyboxShader)
                    {
                        if (skyTexture != null && material.HasProperty("_Tex"))
                            material.SetTexture("_Tex", skyTexture);
                        if (material.HasProperty("_Tint"))
                            material.SetColor("_Tint", skyTint);
                        if (material.HasProperty("_Exposure"))
                            material.SetFloat("_Exposure", skyExposure);
                    }
                    else
                    {
                        if (mainTexture != null && material.HasProperty("_BaseMap"))
                        {
                            material.SetTexture("_BaseMap", mainTexture);
                            material.SetTextureScale("_BaseMap", mainScale);
                            material.SetTextureOffset("_BaseMap", mainOffset);
                        }

                        if (material.HasProperty("_BaseColor"))
                            material.SetColor("_BaseColor", sourceColor);

                        if (normalTexture != null && material.HasProperty("_BumpMap"))
                        {
                            material.SetTexture("_BumpMap", normalTexture);
                            material.EnableKeyword("_NORMALMAP");
                        }

                        if (metallicTexture != null && material.HasProperty("_MetallicGlossMap"))
                            material.SetTexture("_MetallicGlossMap", metallicTexture);

                        if (material.HasProperty("_Smoothness"))
                            material.SetFloat("_Smoothness", smoothness);

                        if (material.HasProperty("_Cutoff"))
                            material.SetFloat("_Cutoff", cutoff);
                    }

                    EditorUtility.SetDirty(material);
                    fixedCount++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            FixTerrains();
            Debug.Log($"URP shader repair complete. Fixed: {fixedCount}; skipped: {skippedCount}.");
        }

        [MenuItem("Tools/Infested Grounds/URP/Fix All Terrains")]
        public static void FixTerrains()
        {
            var terrainShader = Shader.Find(TerrainLitShader);
            if (terrainShader == null)
            {
                Debug.LogError($"Could not find URP terrain shader: {TerrainLitShader}");
                return;
            }

            var fixedCount = 0;
            foreach (var terrain in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            {
                if (terrain.materialTemplate != null && terrain.materialTemplate.shader == terrainShader)
                    continue;

                var safeName = terrain.name.Replace(" ", "_");
                var path = $"Assets/Flooded_Grounds/Content/Materials/{safeName}_URP_Terrain.mat";
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null)
                {
                    material = new Material(terrainShader) { name = $"{safeName}_URP_Terrain" };
                    AssetDatabase.CreateAsset(material, path);
                }
                else
                {
                    material.shader = terrainShader;
                }

                Undo.RecordObject(terrain, "Assign URP terrain material");
                terrain.materialTemplate = material;
                EditorUtility.SetDirty(terrain);
                fixedCount++;
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"URP terrain repair complete. Fixed: {fixedCount} terrain(s).");
        }

        private static Texture GetTexture(Material material, string property)
        {
            return material.HasProperty(property) ? material.GetTexture(property) : null;
        }

        private static Vector2 GetTextureScale(Material material, string property)
        {
            return material.HasProperty(property) ? material.GetTextureScale(property) : Vector2.one;
        }

        private static Vector2 GetTextureOffset(Material material, string property)
        {
            return material.HasProperty(property) ? material.GetTextureOffset(property) : Vector2.zero;
        }

        private static Color GetColor(Material material, string property, Color fallback)
        {
            return material.HasProperty(property) ? material.GetColor(property) : fallback;
        }
    }
}
