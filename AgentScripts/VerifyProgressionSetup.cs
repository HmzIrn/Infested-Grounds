using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class VerifyProgressionSetup
{
    public static string Run()
    {
        StringBuilder sb = new StringBuilder();
        Scene scene = EditorSceneManager.GetActiveScene();
        sb.AppendLine("scene=" + scene.path + " dirty=" + scene.isDirty);
        GameObject[] roots = scene.GetRootGameObjects();
        foreach (string name in new[] { "Point1", "Point2", "Point3" })
        {
            GameObject point = roots.FirstOrDefault(g => g.name == name);
            sb.AppendLine("--- " + name + " ---");
            if (point == null) { sb.AppendLine("MISSING"); continue; }
            foreach (Component c in point.GetComponents<Component>())
                sb.AppendLine("  " + c.GetType().Name);
            CheckpointTrigger trigger = point.GetComponent<CheckpointTrigger>();
            if (trigger != null)
                sb.AppendLine("  trigger idx=" + trigger.ProgressionIndex + " name=" + trigger.DisplayName +
                    " radius=" + trigger.ActivationRadius + " respawn=" + trigger.RespawnPosition +
                    " marker=" + trigger.ObjectiveMarker.position);
            SphereCollider collider = point.GetComponent<SphereCollider>();
            if (collider != null)
                sb.AppendLine("  sphere trigger=" + collider.isTrigger + " radius=" + collider.radius +
                    " center=" + collider.center);
            foreach (Transform child in point.transform)
                sb.AppendLine("  child=" + child.name + " pos=" + child.position + " active=" + child.gameObject.activeSelf);
        }

        GameObject manager = roots.FirstOrDefault(g => g.name == "Level Progression");
        sb.AppendLine("--- MANAGER ---");
        if (manager != null)
        {
            foreach (Component c in manager.GetComponents<Component>())
                sb.AppendLine("  " + c.GetType().Name);
            CheckpointManager cm = manager.GetComponent<CheckpointManager>();
            LevelProgressionManager lpm = manager.GetComponent<LevelProgressionManager>();
            ObjectiveMarkerController omc = manager.GetComponent<ObjectiveMarkerController>();
            sb.AppendLine("  checkpoint count=" + (cm != null ? cm.Checkpoints.Count : -1));
            sb.AppendLine("  progression state=" + (lpm != null ? lpm.CurrentState.ToString() : "null"));
            sb.AppendLine("  marker canvas=" + (omc != null && omc.TargetCanvas != null ? omc.TargetCanvas.name : "null") +
                " margin=" + (omc != null ? omc.ScreenMargin : -1));
            if (cm != null)
                foreach (FieldInfo f in typeof(CheckpointManager).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                {
                    object v = f.GetValue(cm);
                    if (v is Object o)
                        sb.AppendLine("    " + f.Name + "=" + (o != null ? o.name : "null"));
                    else if (v is float || v is int || v is bool)
                        sb.AppendLine("    " + f.Name + "=" + v);
                }
        }

        GameObject spawn = roots.FirstOrDefault(g => g.name == "Enemy Spawn Manager");
        sb.AppendLine("--- SPAWN ---");
        if (spawn != null)
        {
            foreach (Component c in spawn.GetComponents<Component>())
                sb.AppendLine("  " + c.GetType().Name +
                    (c is Behaviour b ? " enabled=" + b.enabled : ""));
            EnemySpawnManager esm = spawn.GetComponent<EnemySpawnManager>();
            if (esm != null)
            {
                sb.AppendLine("  mode=" + esm.CurrentMode + " maxMannequins=" + esm.MannequinMaxActive);
                foreach (FieldInfo f in typeof(EnemySpawnManager).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                {
                    object v = f.GetValue(esm);
                    if (v is Object o)
                        sb.AppendLine("    " + f.Name + "=" + (o != null ? o.name : "null"));
                    else if (v is float || v is int || v is bool || v is System.Enum)
                        sb.AppendLine("    " + f.Name + "=" + v);
                }
            }
        }

        sb.AppendLine("--- OLD BOOTSTRAPS ---");
        sb.AppendLine("mannequin bootstrap count=" + Object.FindObjectsByType<MannequinEncounterBootstrap>(
            FindObjectsInactive.Include, FindObjectsSortMode.None).Length);
        sb.AppendLine("mannequin ai count=" + Object.FindObjectsByType<MannequinAIController>(
            FindObjectsInactive.Include, FindObjectsSortMode.None).Length);

        return sb.ToString();
    }
}
