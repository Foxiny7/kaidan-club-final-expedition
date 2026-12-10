using System.IO;
using UnityEditor;
using UnityEngine;

namespace HakoOnna.Art.EditorTools
{
    // 【占位】 The bandage and the first-aid kit (2026-12-09, healing) until their own models are made: a roll of white
    // cloth and a red tin with a white cross, built from Unity's primitives. Lying on the floor, the origin under the
    // middle, like every Resources/Items model. The real ones replace these files (item_build → item_pack → ItemArtSetup).
    internal static class HealingPlaceholders
    {
        private const string Folder = "Assets/_Art/Generated/Placeholders";
        private const string Items = "Assets/_Art/Resources/Items";

        [MenuItem("Hako/Art/占位：绷带和急救箱", priority = 61)]
        public static void Build()
        {
            Directory.CreateDirectory(Folder);
            var cloth = Material("Mat_Placeholder_Bandage", new Color(.86f, .84f, .78f), .25f);
            var tin = Material("Mat_Placeholder_FirstAidKit", new Color(.62f, .08f, .07f), .45f);
            var cross = Material("Mat_Placeholder_FirstAidCross", new Color(.9f, .89f, .86f), .3f);

            var bandage = new GameObject("Item_Bandage");
            // A roll 7 cm across and 6 cm wide, on its side.
            Part(bandage, PrimitiveType.Cylinder, cloth, new Vector3(0f, .035f, 0f), new Vector3(.07f, .03f, .07f), new Vector3(0f, 0f, 90f));
            Part(bandage, PrimitiveType.Cylinder, cloth, new Vector3(0f, .035f, 0f), new Vector3(.03f, .0305f, .03f), new Vector3(0f, 0f, 90f));
            Save(bandage);

            var kit = new GameObject("Item_FirstAidKit");
            Part(kit, PrimitiveType.Cube, tin, new Vector3(0f, .045f, 0f), new Vector3(.26f, .09f, .18f), Vector3.zero);
            Part(kit, PrimitiveType.Cube, cross, new Vector3(0f, .0915f, 0f), new Vector3(.08f, .004f, .024f), Vector3.zero);
            Part(kit, PrimitiveType.Cube, cross, new Vector3(0f, .0915f, 0f), new Vector3(.024f, .004f, .08f), Vector3.zero);
            Save(kit);
            AssetDatabase.SaveAssets();
            Debug.Log("[HealingPlaceholders] Item_Bandage and Item_FirstAidKit written to " + Items);
        }

        private static Material Material(string name, Color color, float smoothness)
        {
            string path = Folder + "/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(material, path);
            }
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", smoothness);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static void Part(GameObject parent, PrimitiveType shape, Material material, Vector3 at, Vector3 size, Vector3 euler)
        {
            var part = GameObject.CreatePrimitive(shape);
            Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(parent.transform, false);
            part.transform.localPosition = at;
            part.transform.localRotation = Quaternion.Euler(euler);
            part.transform.localScale = size;
            part.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private static void Save(GameObject model)
        {
            PrefabUtility.SaveAsPrefabAsset(model, Items + "/" + model.name + ".prefab");
            Object.DestroyImmediate(model);
        }
    }
}
