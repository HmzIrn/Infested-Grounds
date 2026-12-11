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
        if (HasCentimeterScaledReferenceSkeleton(description))
        {
            // The FBX mesh imports in meters, but this asset's serialized Avatar
            // reference skeleton is 100x smaller. Scale the reference pose only;
            // changing globalScale would also rescale the already-correct mesh.
            SkeletonBone[] skeleton = description.skeleton;
            for (int i = 0; i < skeleton.Length; i++)
            {
                skeleton[i].position *= 100f;
            }
            description.skeleton = skeleton;
            changed = true;
        }

        if (!description.hasTranslationDoF)
        {
            description.hasTranslationDoF = true;
            changed = true;
        }

        if (changed)
            importer.humanDescription = description;

        return changed;
    }

    private static bool HasCentimeterScaledReferenceSkeleton(HumanDescription description)
    {
        SkeletonBone[] skeleton = description.skeleton;
        float hipsHeight = 0f;
        float headTopHeight = 0f;
        bool foundHips = false;
        bool foundHeadTop = false;

        for (int i = 0; i < skeleton.Length; i++)
        {
            if (skeleton[i].name == "mixamorig:Hips")
            {
                hipsHeight = skeleton[i].position.y;
                foundHips = true;
            }
            else if (skeleton[i].name == "mixamorig:HeadTop_End")
            {
                headTopHeight = skeleton[i].position.y;
                foundHeadTop = true;
            }
        }

        // These importer values are ~0.0102 m at the hips and ~0.0018 m for
        // the head tip, while the FBX geometry and animation are human-sized.
        return foundHips && foundHeadTop && hipsHeight > 0.005f && hipsHeight < 0.05f &&
               headTopHeight > 0.0005f && headTopHeight < 0.01f;
    }
}
