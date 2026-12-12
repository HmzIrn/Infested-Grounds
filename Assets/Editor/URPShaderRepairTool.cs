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

                    // Read every value from the source shader before swapping it,
                    // because the URP shader does not expose the legacy properties.
                    var mainTexture = GetTexture(material, "_MainTex");
                    var mainScale = GetTextureScale(material, "_MainTex");
                    var mainOffset = GetTextureOffset(material, "_MainTex");
                    var sourceColor = GetColor(material, "_Color", Color.white);
                    var normalTexture = GetTexture(material, sourceShader == "Flooded_Grounds/Triplanar_BumpSpec" ? "_BumpMap1" : "_BumpMap");
                    var bumpScale = material.HasProperty("_BumpScale") ? material.GetFloat("_BumpScale") : 1f;
                    var metallicTexture = GetTexture(material, "_MetallicGlossMap");
                    if (metallicTexture == null)
                        metallicTexture = GetTexture(material, "_Spc");
                    var specGlossTexture = GetTexture(material, "_SpecGlossMap");
                    var occlusionTexture = GetTexture(material, "_OcclusionMap");
                    var occlusionStrength = material.HasProperty("_OcclusionStrength") ? material.GetFloat("_OcclusionStrength") : 1f;
                    var emissionTexture = GetTexture(material, "_EmissionMap");
                    var emissionColor = GetColor(material, "_EmissionColor", Color.black);
                    var emissionEnabled = material.IsKeywordEnabled("_EMISSION") ||
                                          emissionColor.maxColorComponent > 0f ||
                                          emissionTexture != null;
                    var metallic = material.HasProperty("_Metallic") ? material.GetFloat("_Metallic") : 0f;
                    var smoothness = material.HasProperty("_Glossiness") ? material.GetFloat("_Glossiness")
                        : material.HasProperty("_Smth") ? material.GetFloat("_Smth") : 0.5f;
                    var cutoff = material.HasProperty("_Cutoff") ? material.GetFloat("_Cutoff") : 0.5f;
                    var renderMode = material.HasProperty("_Mode") ? Mathf.RoundToInt(material.GetFloat("_Mode")) : 0;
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

                        if (material.HasProperty("_Color"))
                            material.SetColor("_Color", sourceColor);

                        if (normalTexture != null && material.HasProperty("_BumpMap"))
                        {
                            material.SetTexture("_BumpMap", normalTexture);
                            material.EnableKeyword("_NORMALMAP");
                        }

                        if (material.HasProperty("_BumpScale"))
                            material.SetFloat("_BumpScale", bumpScale);

                        // Built-in Standard used _METALLICGLOSSMAP. URP Lit uses
                        // _METALLICSPECGLOSSMAP for metallic and _SPECGLOSSMAP for specular.
                        if (material.HasProperty("_WorkflowMode"))
                            material.SetFloat("_WorkflowMode", specGlossTexture != null ? 0f : 1f);

                        if (specGlossTexture != null && material.HasProperty("_SpecGlossMap"))
                        {
                            material.SetTexture("_SpecGlossMap", specGlossTexture);
                            material.EnableKeyword("_SPECGLOSSMAP");
                        }
                        else if (metallicTexture != null && material.HasProperty("_MetallicGlossMap"))
                        {
                            material.SetTexture("_MetallicGlossMap", metallicTexture);
                            material.EnableKeyword("_METALLICSPECGLOSSMAP");
                            material.DisableKeyword("_METALLICGLOSSMAP");
                        }

                        if (material.HasProperty("_Metallic"))
                            material.SetFloat("_Metallic", metallic);

                        if (occlusionTexture != null && material.HasProperty("_OcclusionMap"))
                        {
                            material.SetTexture("_OcclusionMap", occlusionTexture);
                            material.EnableKeyword("_OCCLUSIONMAP");
                        }

                        if (material.HasProperty("_OcclusionStrength"))
                            material.SetFloat("_OcclusionStrength", occlusionStrength);

                        if (material.HasProperty("_Smoothness"))
                            material.SetFloat("_Smoothness", smoothness);

                        if (material.HasProperty("_Glossiness"))
                            material.SetFloat("_Glossiness", smoothness);

                        if (emissionEnabled && material.HasProperty("_EmissionMap"))
                        {
                            if (emissionTexture != null)
                                material.SetTexture("_EmissionMap", emissionTexture);
                            if (material.HasProperty("_EmissionColor"))
                                material.SetColor("_EmissionColor",
                                    emissionColor.maxColorComponent > 0f ? emissionColor : Color.white);
                            material.EnableKeyword("_EMISSION");
                            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                        }
                        else
                        {
                            material.DisableKeyword("_EMISSION");
                            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                        }

                        if (material.HasProperty("_Cutoff"))
                            material.SetFloat("_Cutoff", cutoff);

                        ApplyRenderMode(material, renderMode);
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

        private static void ApplyRenderMode(Material material, int renderMode)
        {
            var cutout = renderMode == 1;
            var transparent = renderMode >= 2;

            if (material.HasProperty("_AlphaClip"))
                material.SetFloat("_AlphaClip", cutout ? 1f : 0f);
            if (material.HasProperty("_Surface"))
                material.SetFloat("_Surface", transparent ? 1f : 0f);
            if (material.HasProperty("_Blend"))
                material.SetFloat("_Blend", renderMode == 3 ? 1f : 0f);
            if (material.HasProperty("_SrcBlend"))
                material.SetFloat("_SrcBlend", transparent ? 5f : 1f);
            if (material.HasProperty("_DstBlend"))
                material.SetFloat("_DstBlend", transparent ? 10f : 0f);
            if (material.HasProperty("_SrcBlendAlpha"))
                material.SetFloat("_SrcBlendAlpha", 1f);
            if (material.HasProperty("_DstBlendAlpha"))
                material.SetFloat("_DstBlendAlpha", transparent ? 10f : 0f);
            if (material.HasProperty("_ZWrite"))
                material.SetFloat("_ZWrite", transparent ? 0f : 1f);

            material.SetOverrideTag("RenderType", transparent ? "Transparent" : cutout ? "TransparentCutout" : "Opaque");
            material.renderQueue = renderMode switch
            {
                1 => (int)UnityEngine.Rendering.RenderQueue.AlphaTest,
                2 => (int)UnityEngine.Rendering.RenderQueue.Transparent,
                3 => (int)UnityEngine.Rendering.RenderQueue.Transparent,
                _ => (int)UnityEngine.Rendering.RenderQueue.Geometry
            };

            if (cutout)
                material.EnableKeyword("_ALPHATEST_ON");
            else
                material.DisableKeyword("_ALPHATEST_ON");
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
