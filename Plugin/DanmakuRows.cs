using BiliSaber.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BiliSaber;

internal sealed class DanmakuRows
{
    private readonly TextMeshProUGUI[] rows;
    private readonly LayoutElement[] layouts;
    private readonly VerticalLayoutGroup group;
    private readonly float lineHeight;
    private readonly string listName;
    private float measuredWidth = -1;
    private bool renderFailed;

    public DanmakuRows(VerticalLayoutGroup group, TextMeshProUGUI template, int capacity, float lineHeight)
    {
        this.group = group;
        this.lineHeight = lineHeight;
        listName = group.name;
        rows = new TextMeshProUGUI[capacity];
        layouts = new LayoutElement[capacity];
        group.childControlWidth = group.childControlHeight = true;
        group.childForceExpandWidth = true;
        group.childForceExpandHeight = false;
        group.childAlignment = TextAnchor.UpperLeft;

        for (int index = 0; index < rows.Length; index++)
        {
            var row = index == 0 ? template : UnityEngine.Object.Instantiate(template, group.transform);
            row.alignment = TextAlignmentOptions.TopLeft;
            row.richText = false;
            row.enableWordWrapping = true;
            row.overflowMode = TextOverflowModes.Ellipsis;
            row.raycastTarget = false;
            // BSML text elements can have no LayoutElement even when their parent uses a layout group.
            var layout = row.GetComponent<LayoutElement>();
            if (layout == null) layout = row.gameObject.AddComponent<LayoutElement>();
            layout.preferredHeight = lineHeight;
            rows[index] = row;
            layouts[index] = layout;
        }
    }

    public void Render(IReadOnlyList<ChatMessage> messages)
    {
        try
        {
            RenderRows(messages);
            renderFailed = false;
        }
        catch (Exception ex)
        {
            if (!renderFailed) Plugin.Log.Error($"BiliSaber could not render {listName}: {ex}");
            renderFailed = true;
        }
    }

    private void RenderRows(IReadOnlyList<ChatMessage> messages)
    {
        int first = Math.Max(0, messages.Count - rows.Length);
        int count = messages.Count - first;
        int lines = rows.Length >= 6 && count <= 3 ? 2 : 1;
        float width = ((RectTransform)group.transform).rect.width - group.padding.horizontal;
        bool widthChanged = !Mathf.Approximately(width, measuredWidth);
        for (int index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            row.gameObject.SetActive(index < Math.Max(1, count));
            if (index >= count)
            {
                if (index == 0)
                {
                    layouts[index].preferredHeight = lineHeight;
                    row.text = "暂无弹幕";
                    row.color = Color.white;
                }
                continue;
            }

            var message = messages[first + index];
            string text = SingleLine(message.SenderName) + "：" + SingleLine(message.Text);
            if (row.text != text || widthChanged || row.maxVisibleLines != lines)
            {
                row.text = text;
                row.maxVisibleLines = lines;
                float height = width > 0 ? row.GetPreferredValues(width, float.PositiveInfinity).y : lineHeight;
                layouts[index].preferredHeight = Mathf.Clamp(height, row.fontSize, lineHeight * lines);
            }
            row.color = Color.HSVToRGB(DanmakuColor.Hue(message.SenderId, message.SenderName), .42f, 1f);
        }
        measuredWidth = width;
    }

    private static string SingleLine(string text) => text.Replace('\r', ' ').Replace('\n', ' ');
}
