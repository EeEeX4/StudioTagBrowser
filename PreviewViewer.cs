using System;
using UnityEngine;

public sealed partial class StudioTagBrowser
{
    bool viewerOpen;
    Item viewerItem;
    Texture viewerDetail;
    bool viewerPending, viewerOriginal;
    bool viewerModel, modelDirty, modelPanning;
    Vector2 modelAngle;
    float modelSide, nextModelFrame;
    string viewerFallback;
    float viewerStartAt;
    int viewerControl;
    float viewerZoom = 1;
    Vector2 viewerPan;

    static bool CanViewModel(Item item)
    {
        return item != null && item.Asset != null && !String.IsNullOrEmpty(item.Asset.bundlePath) &&
            !String.IsNullOrEmpty(item.Asset.fileName);
    }

    void OpenViewer()
    {
        BeginViewer(false);
    }

    void OpenModelViewer()
    {
        BeginViewer(true);
    }

    void BeginViewer(bool interactive)
    {
        if (viewerOpen || selectedItem == null) return;
        bool generate = CanViewModel(selectedItem);
        if (!generate && previews.Get(selectedItem.Key) == null) return;
        RequestBlur();
        viewerOpen = true;
        viewerItem = selectedItem;
        viewerModel = interactive;
        nextModelFrame = 0;
        viewerOriginal = false;
        viewerFallback = generate ? UiText.T("高清不可用") : UiText.T("无可渲染模型");
        viewerPending = generate;
        viewerStartAt = Time.realtimeSinceStartup + .18f;
        // The page/batch queue will resume with its own Prepare call on close.
        previews.CancelPreparation();
        previews.ReleaseHeldBundle();
        ResetViewer();
    }

    void UpdateViewer()
    {
        if (viewerModel && viewerDetail != null && modelDirty && Time.realtimeSinceStartup >= nextModelFrame)
        {
            modelDirty = false;
            nextModelFrame = Time.realtimeSinceStartup + 1f / 30f;
            try { previews.RedrawModel(viewerDetail, modelAngle, viewerZoom, viewerPan / Mathf.Max(1, modelSide)); }
            catch (Exception e)
            {
                Debug.LogWarning("[Studio Tag Browser] Model redraw: " + e.Message);
                CloseViewer();
            }
            return;
        }
        if (!viewerPending || Time.realtimeSinceStartup < viewerStartAt || !previews.CanRender) return;
        try
        {
            if (!previews.Prepare(viewerItem.Asset, viewerItem.Mod, true, true)) return;
            if (previews.DetailTooLarge) viewerFallback = UiText.T("模型包超过 512 MiB");
            else viewerDetail = previews.RenderDetail(viewerItem.Asset, detailAngle, viewerModel);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Studio Tag Browser] HD " + viewerItem.Key + ": " + e.Message);
        }
        viewerPending = false;
        previews.CancelPreparation();
    }

    void ResetViewer()
    {
        viewerZoom = 1;
        viewerPan = Vector2.zero;
        modelAngle = detailAngle;
        modelDirty = viewerModel && !ReferenceEquals(viewerDetail, null);
    }

    string DetailProgress()
    {
        int percent = previews.PreparationPercent;
        return percent > 0 && percent < 100 ? UiText.T("正在读取模型 ") + percent + "%" :
            viewerModel ? UiText.T("正在载入 3D 模型…") : UiText.T("正在生成高清预览…");
    }

    void CloseViewer()
    {
        if (viewerPending) previews.CancelPreparation();
        if (viewerModel) previews.ReleaseModel();
        viewerModel = modelDirty = modelPanning = false;
        if (!ReferenceEquals(viewerDetail, null)) ItemPreviews.ReleaseDetail(viewerDetail);
        viewerDetail = null;
        viewerItem = null;
        viewerPending = false;
        viewerOpen = false;
    }

    // Scale about the cursor, then clamp the image edges to the viewport.
    static float LimitPan(float offset, float extent, float viewport)
    {
        float limit = Math.Max(0, (extent - viewport) * .5f);
        return Math.Max(-limit, Math.Min(limit, offset));
    }

    void ZoomViewer(float factor, Vector2 pivot)
    {
        float next = Math.Max(1f, Math.Min(4f, viewerZoom * factor));
        viewerPan = pivot + (viewerPan - pivot) * (next / viewerZoom);
        viewerZoom = next;
        if (viewerModel) modelDirty = true;
    }

    void RotateModel(Vector2 delta)
    {
        modelAngle.x = (modelAngle.x - delta.x * .45f) % 360f;
        modelAngle.y = (modelAngle.y + delta.y * .45f) % 360f;
        modelDirty = true;
    }

    void DrawViewerWindow()
    {
        if (selectedItem == null || selectedItem != viewerItem)
        {
            CloseViewer();
            return;
        }
        var bounds = CenteredDialog(Mathf.Min(1160, Screen.width * .92f), Mathf.Min(1160, Screen.height * .92f));
        GUI.ModalWindow(GetInstanceID() ^ 0x01000000, bounds, DrawViewer, GUIContent.none, GUIStyle.none);
    }

    void DrawViewer(int id)
    {
        var original = previews.Get(selectedItem.Key);
        float width = Mathf.Min(1160, Screen.width * .92f);
        float height = Mathf.Min(1160, Screen.height * .92f);
        DrawFrame(width, height, 44);
        GUI.Label(new Rect(15, 6, width - 350, 32), selectedItem.Title, theme.Title);
        if (viewerModel) GUI.Label(new Rect(width - 328, 8, 88, 28), UiText.T("3D 模型"), theme.Center);
        else if (viewerDetail != null && original != null &&
            GUI.Button(new Rect(width - 328, 8, 88, 28), viewerOriginal ? UiText.T("切回高清") : UiText.T("看原图"), theme.Nav))
            viewerOriginal = !viewerOriginal;
        Texture image = viewerOriginal || viewerDetail == null ? (Texture)original : viewerDetail;
        bool interactive = viewerModel && viewerDetail != null;
        if (ActionButton(new Rect(width - 232, 8, 28, 28), "−", viewerZoom > 1 && (!viewerModel || interactive))) ZoomViewer(.8f, Vector2.zero);
        GUI.Label(new Rect(width - 203, 8, 51, 28), Math.Round(viewerZoom * 100) + "%", theme.Center);
        if (ActionButton(new Rect(width - 151, 8, 28, 28), "+", viewerZoom < 4 && (!viewerModel || interactive))) ZoomViewer(1.25f, Vector2.zero);
        if (GUI.Button(new Rect(width - 114, 8, 54, 28), viewerModel ? UiText.T("重置") : UiText.T("适应"), theme.Nav)) ResetViewer();
        if (GUI.Button(new Rect(width - 51, 8, 40, 28), "×", theme.Ghost))
        {
            CloseViewer();
            return;
        }
        var area = new Rect(10, 54, width - 20, height - 98);
        DrawRoundedFill(area, BrowserTheme.Well);
        if (image == null || (viewerModel && !interactive))
        {
            GUI.Label(area, viewerPending ? DetailProgress() : viewerFallback + UiText.T("，按 Esc 返回详情"), theme.Hint);
            return;
        }
        var evt = Event.current;
        int control = GUIUtility.GetControlID(481703, FocusType.Passive);
        switch (evt.GetTypeForControl(control))
        {
            case EventType.ScrollWheel:
                if (area.Contains(evt.mousePosition))
                {
                    ZoomViewer(evt.delta.y < 0 ? 1.25f : .8f, evt.mousePosition - area.center);
                    evt.Use();
                }
                break;
            case EventType.MouseDown:
                if ((evt.button == 0 || (interactive && evt.button == 1)) && area.Contains(evt.mousePosition))
                {
                    modelPanning = evt.button == 1;
                    GUIUtility.hotControl = viewerControl = control;
                    evt.Use();
                }
                break;
            case EventType.MouseDrag:
                if (GUIUtility.hotControl == control)
                {
                    if (interactive && !modelPanning) RotateModel(evt.delta);
                    else
                    {
                        viewerPan += evt.delta;
                        if (interactive) modelDirty = true;
                    }
                    evt.Use();
                }
                break;
            case EventType.MouseUp:
                if (GUIUtility.hotControl == control && evt.button == (modelPanning ? 1 : 0))
                {
                    GUIUtility.hotControl = viewerControl = 0;
                    evt.Use();
                }
                break;
        }

        if (interactive)
        {
            modelSide = Mathf.Min(area.width, area.height);
            viewerPan.x = LimitPan(viewerPan.x, modelSide * viewerZoom, modelSide);
            viewerPan.y = LimitPan(viewerPan.y, modelSide * viewerZoom, modelSide);
            GUI.DrawTexture(new Rect(area.center.x - modelSide / 2, area.center.y - modelSide / 2, modelSide, modelSide), image);
            GUI.Label(new Rect(12, height - 39, width - 24, 32),
                UiText.T("左键旋转    ·    滚轮缩放    ·    放大后右键平移    ·    Esc 返回详情"), theme.Hint);
            return;
        }
        float scale = Mathf.Min(area.width / image.width, area.height / image.height) * viewerZoom;
        float w = image.width * scale, h = image.height * scale;
        viewerPan.x = LimitPan(viewerPan.x, w, area.width);
        viewerPan.y = LimitPan(viewerPan.y, h, area.height);
        GUI.BeginGroup(area);
        GUI.DrawTexture(new Rect((area.width - w) / 2 + viewerPan.x, (area.height - h) / 2 + viewerPan.y, w, h), image);
        GUI.EndGroup();
        string source = viewerPending ? DetailProgress() :
            viewerDetail == null ? viewerFallback + UiText.T("，显示原图") : viewerOriginal ? UiText.T("原图") : UiText.T("高清");
        GUI.Label(new Rect(12, height - 39, width - 24, 32),
            source + "    " + image.width + " × " + image.height + UiText.T("    ·    滚轮缩放    ·    拖动查看    ·    Esc 返回详情"), theme.Hint);
    }
}
