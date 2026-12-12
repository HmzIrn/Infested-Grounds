using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>Imports the supplied Mixamo zombie as a retargetable Humanoid model.</summary>
[InitializeOnLoad]
public sealed class InfestedZombieModelImporter : AssetPostprocessor
{
    private const string WalkerModelPath = "Assets/Resources/InfestedGrounds/Zombie/Models/Walker.fbx";
    private const string ModelsFolder = "Assets/Resources/InfestedGrounds/Zombie/Models/";
    private const string AnimationPackPath = "Assets/Resources/InfestedGrounds/Zombie/Animations/Pack";
    private const string Pack1Folder = "Assets/Resources/InfestedGrounds/Zombie/Animations/Pack1";
    private const string Pack2Folder = "Assets/Resources/InfestedGrounds/Zombie/Animations/Pack2";

    static InfestedZombieModelImporter()
    {
        EditorApplication.delayCall += EnsureZombieImports;
    }

    private static void EnsureZombieImports()
    {
        EditorApplication.delayCall -= EnsureZombieImports;
        string[] searchFolders = { ModelsFolder.TrimEnd('/'), Pack1Folder, Pack2Folder };
        string[] modelGuids = AssetDatabase.FindAssets("t:Model", searchFolders);
        foreach (string guid in modelGuids)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null)
                continue;

            bool changed = path.StartsWith(AnimationPackPath, StringComparison.OrdinalIgnoreCase)
                ? ConfigureAnimationImporter(importer, path)
                : ConfigureCharacterImporter(importer,
                    string.Equals(path, WalkerModelPath, StringComparison.OrdinalIgnoreCase));
            if (changed)
                importer.SaveAndReimport();
        }
    }

    private void OnPreprocessModel()
    {
        if (assetPath.StartsWith(ModelsFolder, StringComparison.OrdinalIgnoreCase))
        {
            ConfigureCharacterImporter((ModelImporter)assetImporter, assetPath == WalkerModelPath);
            return;
        }

        if (assetPath.StartsWith(AnimationPackPath, StringComparison.OrdinalIgnoreCase))
            ConfigureAnimationImporter((ModelImporter)assetImporter, assetPath);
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

    private static bool ConfigureCharacterImporter(ModelImporter importer, bool isWalker)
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

        if (isWalker && ConfigureImporter(importer))
            changed = true;
        else if (EnableTranslationDoF(importer))
            changed = true;
        return changed;
    }

    private static bool ConfigureAnimationImporter(ModelImporter importer, string path)
    {
        bool changed = false;
        if (!importer.importAnimation)
        {
            importer.importAnimation = true;
            changed = true;
        }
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
        if (EnableTranslationDoF(importer))
            changed = true;

        ModelImporterClipAnimation[] clips = importer.clipAnimations;
        if (clips.Length == 0)
            clips = importer.defaultClipAnimations;
        string clipName = Path.GetFileNameWithoutExtension(path);
        bool loop = clipName.IndexOf("idle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    clipName.IndexOf("walk", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    clipName.IndexOf("run", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    clipName.IndexOf("crawl", StringComparison.OrdinalIgnoreCase) >= 0;
        for (int i = 0; i < clips.Length; i++)
        {
            if (clips[i].name != clipName)
            {
                clips[i].name = clipName;
                changed = true;
            }
            if (clips[i].loopTime != loop)
            {
                clips[i].loopTime = loop;
                changed = true;
            }
        }
        if (changed && clips.Length > 0)
        {
            importer.clipAnimations = clips;
        }
        return changed;
    }

    private static bool EnableTranslationDoF(ModelImporter importer)
    {
        HumanDescription description = importer.humanDescription;
        if (description.hasTranslationDoF)
            return false;

        description.hasTranslationDoF = true;
        importer.humanDescription = description;
        return true;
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
