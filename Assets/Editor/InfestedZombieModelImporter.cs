using System;
using UnityEditor;
using UnityEngine;

/// <summary>Imports the supplied Mixamo zombie as a retargetable Humanoid model.</summary>
[InitializeOnLoad]
public sealed class InfestedZombieModelImporter : AssetPostprocessor
{
    private const string ModelPath = "Assets/Resources/InfestedGrounds/Zombie/Model/Zombie.fbx";

    static InfestedZombieModelImporter()
    {
        EditorApplication.delayCall += EnsureModelRig;
    }

    private static void EnsureModelRig()
    {
        EditorApplication.delayCall -= EnsureModelRig;
        ModelImporter importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        if (importer == null)
            return;

        if (ConfigureImporter(importer))
            importer.SaveAndReimport();
    }

    private void OnPreprocessModel()
    {
        if (!assetPath.EndsWith("/Resources/InfestedGrounds/Zombie/Model/Zombie.fbx", StringComparison.OrdinalIgnoreCase))
            return;

        ConfigureImporter((ModelImporter)assetImporter);
    }

    private static bool ConfigureImporter(ModelImporter importer)
    {
        bool changed = false;
        if (importer.animationType != ModelImporterAnimationType.Human)
        {
            importer.animationType = ModelImporterAnimationType.Human;
            changed = true;
        }
        if (importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
        {
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            changed = true;
        }
        if (!Mathf.Approximately(importer.globalScale, 1f))
        {
            importer.globalScale = 1f;
            changed = true;
        }

        HumanDescription description = importer.humanDescription;
        if (!description.hasTranslationDoF)
        {
            description.hasTranslationDoF = true;
            importer.humanDescription = description;
            changed = true;
        }

        return changed;
    }
}
