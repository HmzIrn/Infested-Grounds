using System.Linq;
using System.Reflection;
using System.Text;
using InfimaGames.LowPolyShooterPack;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class InspectProgression
{
    public static string Run()
    {
        StringBuilder sb = new StringBuilder();
        Scene scene = EditorSceneManager.GetActiveScene();
        sb.AppendLine("scene=" + scene.path + " dirty=" + scene.isDirty);

        sb.AppendLine("--- ROOT OBJECTS ---");
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            sb.AppendLine(root.name + " active=" + root.activeSelf + " pos=" + root.transform.position);
        }

        sb.AppendLine("--- POINTS ---");
        foreach (string pointName in new[] { "point1", "point2", "point3" })
        {
            GameObject point = scene.GetRootGameObjects().FirstOrDefault(g => g.name == pointName);
            if (point == null)
            {
                // search inactive/deep
                point = Resources.FindObjectsOfTypeAll<Transform>()
                    .Where(t => t != null && t.gameObject.scene == scene && t.name == pointName)
                    .Select(t => t.gameObject).FirstOrDefault();
            }
            if (point == null) { sb.AppendLine(pointName + ": NOT FOUND"); continue; }
            sb.AppendLine(pointName + " active=" + point.activeInHierarchy +
                " pos=" + point.transform.position + " rot=" + point.transform.eulerAngles +
                " parent=" + (point.transform.parent != null ? point.transform.parent.name : "root"));
            foreach (Component c in point.GetComponents<Component>())
            {
                if (c == null) { sb.AppendLine("  component: MISSING"); continue; }
                sb.AppendLine("  component: " + c.GetType().Name);
                if (c is Collider collider)
                    sb.AppendLine("    collider isTrigger=" + collider.isTrigger +
                        " bounds=" + collider.bounds.size + " center=" + collider.bounds.center +
                        " enabled=" + collider.enabled);
            }
            foreach (Transform child in point.transform)
                sb.AppendLine("  child: " + child.name + " localPos=" + child.localPosition +
                    " active=" + child.gameObject.activeSelf);
        }

        sb.AppendLine("--- PLAYER ---");
        CharacterBehaviour character = Object.FindFirstObjectByType<CharacterBehaviour>(FindObjectsInactive.Include);
        if (character != null)
        {
            Transform p = character.transform;
            sb.AppendLine("player=" + p.name + " pos=" + p.position + " rot=" + p.eulerAngles);
            foreach (Component c in p.GetComponents<Component>())
                sb.AppendLine("  " + (c != null ? c.GetType().Name : "MISSING") +
                    (c is Behaviour b ? " enabled=" + b.enabled : ""));
            Camera cam = p.GetComponentInChildren<Camera>(true);
            sb.AppendLine("camera=" + (cam != null ? cam.name + " pos=" + cam.transform.position +
                " depth=" + cam.depth + " culling=" + cam.cullingMask : "none"));
        }

        sb.AppendLine("--- CANVASES ---");
        foreach (Canvas canvas in Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            sb.AppendLine("Canvas " + canvas.name + " render=" + canvas.renderMode +
                " order=" + canvas.sortingOrder + " root=" + (canvas.transform.parent == null));
            foreach (Transform child in canvas.transform)
                sb.AppendLine("  child: " + child.name + " (" + child.GetType().Name + ")");
        }

        sb.AppendLine("--- ZOMBIES ---");
        foreach (ZombieEncounterBootstrap zb in Object.FindObjectsByType<ZombieEncounterBootstrap>(FindObjectsSortMode.None))
        {
            sb.AppendLine("ZombieEncounterBootstrap on " + zb.gameObject.name + " enabled=" + zb.enabled);
            System.Type t = zb.GetType();
            foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
            {
                object v = f.GetValue(zb);
                if (v is Object o)
                    sb.AppendLine("  " + f.Name + " = " + (o != null ? o.name : "null"));
                else if (v is float || v is int || v is bool || v is string)
                    sb.AppendLine("  " + f.Name + " = " + v);
            }
        }
        sb.AppendLine("live zombies=" + Object.FindObjectsByType<InfestedZombie>(FindObjectsSortMode.None).Length);

        sb.AppendLine("--- MANNEQUIN ---");
        foreach (MannequinEncounterBootstrap mb in Object.FindObjectsByType<MannequinEncounterBootstrap>(FindObjectsSortMode.None))
        {
            sb.AppendLine("MannequinEncounterBootstrap on " + mb.gameObject.name + " enabled=" + mb.enabled);
        }
        sb.AppendLine("managers=" + Object.FindObjectsByType<MannequinEncounterManager>(FindObjectsSortMode.None).Length);
        sb.AppendLine("live mannequins=" + Object.FindObjectsByType<MannequinAIController>(FindObjectsSortMode.None).Length);

        sb.AppendLine("--- TAGS/LAYERS ---");
        foreach (GameObject go in Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None).Take(0)) { }
        sb.AppendLine("Player tag exists=" + (LayerMask.NameToLayer("Default") >= 0));

        return sb.ToString();
    }
}
