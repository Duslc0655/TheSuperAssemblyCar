using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 乘客角色一鍵建置：FBX 設成 Humanoid → 掛共用的乘客 Animator（坐著待機／開車晃動／轉方向盤）
/// → 依身材自動做 ragdoll（軀幹碰撞體照網格算，背包也包進去）→ 試播坐姿量坐高 → 存成 Resources/Characters 的 prefab。
/// 新角色：Blender 用同一套骨頭名稱匯出 FBX，丟到 Art/Characters/角色名/，呼叫 Build，再在 PassengerAvatar.Library 加一行。
/// </summary>
public static class PassengerAvatarBuilder
{
    public const string SharedController = "Assets/MoveEvolution/Art/Characters/GrandmaLin/GrandmaLin_Passenger.controller";
    public const string PhysMat = "Assets/MoveEvolution/Art/Characters/GrandmaLin/PassengerBody.physicMaterial";

    public static string Build(string modelPath, string prefabName, float massScale = 1f)
    {
        var mi = (ModelImporter)AssetImporter.GetAtPath(modelPath);
        mi.animationType = ModelImporterAnimationType.Human;
        mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        mi.importAnimation = false;
        mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        mi.SaveAndReimport();
        var avatar = AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Avatar>().FirstOrDefault();
        if (avatar == null || !avatar.isValid || !avatar.isHuman) return "Avatar 無效：骨頭名稱要跟阿嬤一樣";

        var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
        go.name = prefabName;
        try
        {
            var anim = go.GetComponent<Animator>() ?? go.AddComponent<Animator>();
            var ctrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(SharedController);
            anim.runtimeAnimatorController = ctrl;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            var all = go.GetComponentsInChildren<Transform>();
            System.Func<string, Transform> B = n => all.First(x => x.name == n);
            var smr = go.GetComponentInChildren<SkinnedMeshRenderer>();
            var pm = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(PhysMat);

            // 靜止姿勢下，每個頂點歸給權重最大的骨頭 → 用來量各段身體的範圍
            var mesh = smr.sharedMesh; var verts = mesh.vertices; var bw = mesh.boneWeights; var bones = smr.bones;
            var world = new Vector3[verts.Length]; var owner = new string[verts.Length];
            for (int i = 0; i < verts.Length; i++) { world[i] = smr.transform.TransformPoint(verts[i]); owner[i] = bones[bw[i].boneIndex0].name; }
            System.Func<string[], Bounds> Region = names =>
            {
                bool any = false; var b = new Bounds();
                for (int i = 0; i < world.Length; i++) if (names.Contains(owner[i])) { if (!any) { b = new Bounds(world[i], Vector3.zero); any = true; } else b.Encapsulate(world[i]); }
                return b;
            };
            float minY = world.Min(v => v.y), maxY = world.Max(v => v.y);
            float k = (maxY - minY) / 1.6f;   // 以 1.6 m 的阿嬤為基準縮放四肢粗細

            var hips = B("Hips"); var spine = B("Spine"); var head = B("Head");
            var bodies = new List<Rigidbody>(); var cols = new List<Collider>();
            System.Func<Transform, float, Rigidbody> Body = (t, m) => { var rb = t.gameObject.AddComponent<Rigidbody>(); rb.mass = m * massScale; rb.linearDamping = 0.05f; rb.angularDamping = 0.4f; bodies.Add(rb); return rb; };
            System.Action<Transform, Bounds> Box = (t, wb) =>
            {
                var c = t.gameObject.AddComponent<BoxCollider>(); c.center = t.InverseTransformPoint(wb.center);
                var s = Vector3.zero;
                for (int i = 0; i < 3; i++) { var ax = t.TransformDirection(i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward); s[i] = Mathf.Abs(ax.x) * wb.size.x + Mathf.Abs(ax.y) * wb.size.y + Mathf.Abs(ax.z) * wb.size.z; }
                c.size = s; c.sharedMaterial = pm; cols.Add(c);
            };
            System.Action<Transform, Vector3, float> Capsule = (t, endW, r) =>
            {
                var lv = t.InverseTransformPoint(endW); int ax = 0; float best = 0;
                for (int i = 0; i < 3; i++) if (Mathf.Abs(lv[i]) > best) { best = Mathf.Abs(lv[i]); ax = i; }
                var c = t.gameObject.AddComponent<CapsuleCollider>(); c.direction = ax; c.center = lv * 0.5f; c.radius = r; c.height = lv.magnitude + 2 * r; c.sharedMaterial = pm; cols.Add(c);
            };
            System.Action<Rigidbody, Rigidbody, float, float, float, float> Joint = (rb, parent, lo, hi, s1, s2) =>
            {
                var j = rb.gameObject.AddComponent<CharacterJoint>(); j.connectedBody = parent;
                j.axis = rb.transform.InverseTransformDirection(Vector3.right); j.swingAxis = rb.transform.InverseTransformDirection(Vector3.forward);
                j.lowTwistLimit = new SoftJointLimit { limit = lo }; j.highTwistLimit = new SoftJointLimit { limit = hi };
                j.swing1Limit = new SoftJointLimit { limit = s1 }; j.swing2Limit = new SoftJointLimit { limit = s2 };
                j.enableProjection = true; j.enablePreprocessing = false;
            };

            var rbH = Body(hips, 0.15f); Box(hips, Region(new[] { "Hips" }));
            var rbS = Body(spine, 0.15f); Box(spine, Region(new[] { "Spine", "Chest" })); Joint(rbS, rbH, -20, 20, 10, 10);
            float headTop = maxY - head.position.y;
            var rbHd = Body(head, 0.06f);
            var hs = head.gameObject.AddComponent<SphereCollider>();
            hs.center = head.InverseTransformPoint(head.position + Vector3.up * headTop * 0.47f);
            hs.radius = (headTop * 0.53f) / Mathf.Max(1e-4f, head.lossyScale.x); hs.sharedMaterial = pm; cols.Add(hs);
            Joint(rbHd, rbS, -40, 25, 25, 25);
            foreach (var side in new[] { "Left", "Right" })
            {
                var ua = B(side + "UpperArm"); var la = B(side + "LowerArm"); var hd = B(side + "Hand");
                var ul = B(side + "UpperLeg"); var ll = B(side + "LowerLeg"); var ft = B(side + "Foot");
                var r1 = Body(ua, 0.025f); Capsule(ua, la.position, 0.055f * k); Joint(r1, rbS, -70, 10, 50, 50);
                var r2 = Body(la, 0.02f); Capsule(la, hd.position + (hd.position - la.position).normalized * 0.1f * k, 0.045f * k); Joint(r2, r1, -5, 130, 10, 10);   // 手肘：正的才是往前彎（實測過），負的是反折
                var r3 = Body(ul, 0.05f); Capsule(ul, ll.position, 0.08f * k); Joint(r3, rbH, -20, 70, 30, 20);
                var r4 = Body(ll, 0.035f); Capsule(ll, ft.position, 0.065f * k); Joint(r4, r3, -80, 0, 5, 5);
            }
            var pa = go.AddComponent<PassengerAvatar>();
            pa.animator = anim; pa.hips = hips; pa.bodies = bodies.ToArray(); pa.colliders = cols.ToArray();

            // 試播坐姿：量屁股高度、坐高
            var ac = ctrl as UnityEditor.Animations.AnimatorController;
            var idle = ac.layers[0].stateMachine.defaultState.motion as AnimationClip;
            float hipsRestToSeat = hips.position.y - Region(new[] { "Hips" }).min.y;
            AnimationMode.StartAnimationMode();
            AnimationMode.SampleAnimationClip(go, idle, 0f);
            float hipsY = go.transform.InverseTransformPoint(hips.position).y;
            float headY = go.transform.InverseTransformPoint(head.position).y;
            AnimationMode.StopAnimationMode();
            pa.seatHeight = hipsY - hipsRestToSeat * 0.6f;
            pa.seatedHeight = headY + headTop - pa.seatHeight;

            System.IO.Directory.CreateDirectory("Assets/MoveEvolution/Resources/Characters");
            var path = "Assets/MoveEvolution/Resources/Characters/" + prefabName + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(go, path);
            return path + "  身高 " + (maxY - minY).ToString("0.00") + " m，坐墊高 " + pa.seatHeight.ToString("0.00") + "，坐高 " + pa.seatedHeight.ToString("0.00") + "，ragdoll " + bodies.Count + " 段";
        }
        finally { Object.DestroyImmediate(go); }
    }
}
