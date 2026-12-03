using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 車廠的「顧客訂單」：委託看板。左邊是委託人清單（口碑不夠的還接不到），
/// 右邊是委託簡報：身體條件、載物特性、環境預報。按「接下委託」就進組裝。
/// </summary>
public class CommissionBoard : MonoBehaviour
{
    readonly Color ink = new Color(0.15f, 0.15f, 0.15f);
    readonly Color itemColor = new Color(0.25f, 0.27f, 0.30f, 1f);
    readonly Color activeColor = new Color(0.80f, 0.20f, 0.18f, 1f);

    GameObject root;
    Text header, detail;
    Button acceptBtn;
    Text acceptLabel;
    readonly List<Button> items = new List<Button>();
    int shownId = 1;
    System.Action onAccept;

    public GameObject Build(Transform canvas, System.Action accepted)
    {
        onAccept = accepted;
        var p = UiKit.Panel(canvas, "CommissionBoard", new Color(0.95f, 0.94f, 0.90f, 0.97f));
        UiKit.Anchor(p.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-400f, 0f), new Vector2(1000f, 760f));
        root = p.gameObject;
        var pr = p.rectTransform;

        header = UiKit.Label(pr, "Header", "", 36, FontStyle.Bold, ink, TextAnchor.MiddleLeft);
        UiKit.Anchor(header.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(30f, -20f), new Vector2(940f, 56f));
        header.supportRichText = true;

        float y = -96f;
        foreach (var c in CommissionBook.All)
        {
            int id = c.id;
            var b = UiKit.Button(pr, "Item" + id, "", 26, itemColor);
            UiKit.Anchor((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(30f, y), new Vector2(280f, 96f));
            b.onClick.AddListener(() => { shownId = id; Refresh(); });
            items.Add(b);
            y -= 108f;
        }

        detail = UiKit.Label(pr, "Detail", "", 20, FontStyle.Normal, ink, TextAnchor.UpperLeft);
        UiKit.Anchor(detail.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(340f, -96f), new Vector2(630f, 560f));
        detail.supportRichText = true;

        acceptBtn = UiKit.Button(pr, "Accept", "接下委託", 32, new Color(0.13f, 0.45f, 0.26f, 1f));
        UiKit.Anchor((RectTransform)acceptBtn.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-30f, 26f), new Vector2(320f, 70f));
        acceptLabel = acceptBtn.GetComponentInChildren<Text>();
        acceptBtn.onClick.AddListener(Accept);

        var test = UiKit.Button(pr, "TestUnlock", "", 18, new Color(0.45f, 0.45f, 0.48f, 1f));
        UiKit.Anchor((RectTransform)test.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(30f, 26f), new Vector2(250f, 44f));
        test.onClick.AddListener(() => { PlayerProgress.UnlockAllCommissions = !PlayerProgress.UnlockAllCommissions; Refresh(); });
        var reset = UiKit.Button(pr, "Reset", "重置進度", 18, new Color(0.55f, 0.3f, 0.3f, 1f));
        UiKit.Anchor((RectTransform)reset.transform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(290f, 26f), new Vector2(150f, 44f));
        reset.onClick.AddListener(() => { PlayerProgress.ResetAll(); Refresh(); });

        if (TestDriveSession.CommissionId > 0) shownId = TestDriveSession.CommissionId;
        Refresh();
        return root;
    }

    public void Refresh()
    {
        if (root == null) return;
        header.text = "委託看板　<size=24>點數 " + PlayerProgress.Points + "　口碑 " + PlayerProgress.Reputation + "（好評越多，客源越多）</size>";

        var list = CommissionBook.All;
        for (int i = 0; i < list.Count && i < items.Count; i++)
        {
            var c = list[i];
            bool ok = PlayerProgress.IsAvailable(c);
            int stars = PlayerProgress.BestStars(c.id);
            string label = c.client + "\n" + (ok ? (stars > 0 ? new string('★', stars) + new string('☆', 3 - stars) : c.identity) : "口碑 " + c.requiredReputation + " 解鎖");
            items[i].GetComponentInChildren<Text>().text = label;
            UiKit.SetButtonColor(items[i], c.id == shownId ? activeColor : ok ? itemColor : new Color(0.5f, 0.5f, 0.52f, 1f));
        }
        var testText = root.transform.Find("TestUnlock").GetComponentInChildren<Text>();
        testText.text = PlayerProgress.UnlockAllCommissions ? "測試：全部委託已開放" : "測試：開放全部委託";

        var cm = CommissionBook.Get(shownId);
        if (cm == null) return;
        detail.text = Describe(cm);
        bool avail = PlayerProgress.IsAvailable(cm);
        bool current = TestDriveSession.CommissionId == cm.id;
        acceptBtn.interactable = avail;
        acceptLabel.text = !avail ? "口碑不夠（需要 " + cm.requiredReputation + "）" : current ? "繼續這個委託" : "接下委託";
    }

    static string Describe(Commission c)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("<size=30><b>" + c.client + "</b></size>　" + c.identity + "｜" + c.purpose);
        sb.AppendLine("<i>「" + c.quote + "」</i>");
        sb.AppendLine();
        sb.AppendLine("<b>身體條件與脆弱指標</b>");
        sb.AppendLine(c.bodyNote);
        foreach (var p in c.passengers)
            sb.AppendLine("・乘客 " + p.name + "：耐受 " + p.comfortG.ToString("0.00") + " G，瞬間超過 " + p.ejectG.ToString("0.0") + " G 會被甩出");
        sb.AppendLine();
        sb.AppendLine("<b>載物特性</b>");
        foreach (var g in c.cargo)
        {
            var tags = new List<string>();
            if (g.fragileG < 0.7f) tags.Add("易碎");
            if (g.fearsWater) tags.Add("怕水");
            if (g.size.y >= 1f) tags.Add("又高又佔風");
            if (g.mass >= 1.5f) tags.Add("很重");
            sb.AppendLine("・" + g.name + "（" + string.Join("、", tags) + "）：急煞超過 " + g.slideG.ToString("0.00") + " G 沒固定會飛出去");
        }
        sb.AppendLine();
        sb.AppendLine("<b>環境預報</b>");
        foreach (var cat in new[] { "天氣", "地形", "突發" })
        {
            var names = new List<string>();
            foreach (var h in c.hazards) if (Commission.HazardCategory(h.kind) == cat) names.Add(Commission.HazardName(h.kind));
            sb.AppendLine("・" + cat + "：" + (names.Count > 0 ? string.Join("、", names) : "無"));
        }
        sb.AppendLine();
        sb.AppendLine("<b>目的地</b>　" + c.destinationName);
        sb.Append("需要：座椅 " + c.passengers.Count + " 個、載物籃 " + c.cargo.Count + " 個");
        return sb.ToString();
    }

    void Accept()
    {
        var cm = CommissionBook.Get(shownId);
        if (cm == null || !PlayerProgress.IsAvailable(cm)) return;
        TestDriveSession.CommissionId = cm.id;
        Refresh();
        if (onAccept != null) onAccept();
    }
}
