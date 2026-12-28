#if ENGINE
using FrooxEngine;
using FrooxEngine.UIX;

namespace Resonite.Objects.EngineTests;

internal readonly record struct RowRect(float Left, float Width, float Height, float Top, float Bottom);

internal static class UixLayout
{
    // The rows are the stack's children in order, as spec ids name them only in the text.
    public static List<RowRect> RowRects(Slot root) => root.GetComponentInChildren<VerticalLayout>().Slot.Children
        .Select(slot => slot.GetComponent<RectTransform>().LocalComputeRect)
        .Select(rect => new RowRect(rect.xmin, rect.width, rect.height, rect.ymax, rect.ymin))
        .ToList();
}
#endif
