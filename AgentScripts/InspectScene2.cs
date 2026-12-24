using System.Text;
using InfimaGames.LowPolyShooterPack;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public static class InspectScene2
{
    public static string Run()
    {
        StringBuilder sb = new StringBuilder();
        Scene scene = EditorSceneManager.GetActiveScene();
        sb.AppendLine("scene=" + scene.path + " dirty=" + scene.isDirty);

        sb.AppendLine("--- POINTS ---");
        foreach (string pointName in new[] { "Point1", "Point2", "Point3" })
        {
            GameObject point = null;
            foreach (GameObject root in scene.GetRootGameObjects())
                if (root.name == pointName) { point = root; break; }
            if (point == null) { sb.AppendLine(pointName + ": NOT FOUND"); continue; }
            sb.AppendLine(pointName + " pos=" + point.transform.position + " rot=" + point.transform.eulerAngles +
                " children=" + point.transform.childCount);
            foreach (Component c in point.GetComponents<Component>())
                sb.AppendLine("  component: " + (c != null ? c.GetType().Name : "MISSING"));
            foreach (Transform child in point.transform)
                sb.AppendLine("  child: " + child.name + " pos=" + child.position);
        }

        sb.AppendLine("--- PLAYER ---");
        CharacterBehaviour character = Object.FindFirstObjectByType<CharacterBehaviour>(FindObjectsInactive.Include);
        if (character != null)
        {
            Transform p = character.transform;
            sb.AppendLine("player=" + p.name + " pos=" + p.position);
            foreach (Component c in p.GetComponents<Component>())
            {
                string extra = "";
                if (c is Behaviour b) extra = " enabled=" + b.enabled;
                if (c is Rigidbody rb) extra = " mass=" + rb.mass + " kinematic=" + rb.isKinematic +
                    " gravity=" + rb.useGravity + " constraints=" + rb.constraints;
                if (c is CapsuleCollider cc) extra = " trigger=" + cc.isTrigger + " height=" + cc.height +
                    " center=" + cc.center + " layer=" + cc.gameObject.layer;
                if (c is CharacterController chc) extra = " isTrigger=" + chc.isTrigger;
                sb.AppendLine("  " + (c != null ? c.GetType().Name : "MISSING") + extra);
            }
            sb.AppendLine("tag=" + p.tag + " layer=" + LayerMask.LayerToName(p.gameObject.layer));
        }

        sb.AppendLine("--- CANVASES (editor objects) ---");
        foreach (Canvas canvas in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            sb.AppendLine("Canvas " + canvas.name + " render=" + canvas.renderMode +
                " order=" + canvas.sortingOrder + " scene=" + canvas.gameObject.scene.name);
            foreach (Transform child in canvas.transform)
                sb.AppendLine("  child: " + child.name + " active=" + child.gameObject.activeSelf);
        }

        sb.AppendLine("--- HUD / UI RAYCASTERS ---");
        foreach (CanvasGroup group in Object.FindObjectsByType<CanvasGroup>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            sb.AppendLine("CanvasGroup " + group.name);

        sb.AppendLine("--- MANAGERS ---");
        foreach (MonoBehaviour mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            string typeName = mb.GetType().Name;
            if (typeName.Contains("Bootstrap") || typeName.Contains("Manager"))
                sb.AppendLine(mb.gameObject.name + " -> " + typeName + " enabled=" + mb.enabled +
                    " active=" + mb.gameObject.activeInHierarchy);
        }

        sb.AppendLine("--- TERRAIN ---");
        foreach (Terrain terrain in Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            sb.AppendLine("Terrain " + terrain.name + " pos=" + terrain.transform.position +
                " size=" + terrain.terrainData.size + " parent=" + (terrain.transform.parent != null ? terrain.transform.parent.name : "root"));

        sb.AppendLine("--- PREFAB RESOURCES ---");
        sb.AppendLine("walker=" + (Resources.Load<GameObject>("InfestedGrounds/Zombie/Prefabs/Walker") != null));
        sb.AppendLine("maynard=" + (Resources.Load<GameObject>("InfestedGrounds/Zombie/Prefabs/Maynard") != null));
        sb.AppendLine("mannequin=" + (Resources.Load<GameObject>("InfestedGrounds/Zombie/Prefabs/Mannequin") != null));

        return sb.ToString();
    }
}
