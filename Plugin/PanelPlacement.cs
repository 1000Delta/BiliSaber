using UnityEngine;

namespace BiliSaber;

internal readonly struct PanelPlacement
{
    private const string DistanceKey = "BiliSaber.PanelDistance";
    private const string AngleKey = "BiliSaber.PanelAngle";
    private const string HeightKey = "BiliSaber.PanelHeight";

    public PanelPlacement(float distance, float angle, float height)
    {
        Distance = Mathf.Clamp(distance, 1f, 12f);
        Angle = Mathf.Clamp(angle, -180f, 180f);
        Height = Mathf.Clamp(height, .5f, 5f);
    }

    public float Distance { get; }
    public float Angle { get; }
    public float Height { get; }

    public static PanelPlacement? Load()
    {
        float distance = PlayerPrefs.GetFloat(DistanceKey, float.NaN);
        float angle = PlayerPrefs.GetFloat(AngleKey, float.NaN);
        float height = PlayerPrefs.GetFloat(HeightKey, float.NaN);
        return IsFinite(distance) && IsFinite(angle) && IsFinite(height)
            ? new PanelPlacement(distance, angle, height)
            : (PanelPlacement?)null;
    }

    public void Store()
    {
        PlayerPrefs.SetFloat(DistanceKey, Distance);
        PlayerPrefs.SetFloat(AngleKey, Angle);
        PlayerPrefs.SetFloat(HeightKey, Height);
    }

    public static void Clear()
    {
        PlayerPrefs.DeleteKey(DistanceKey);
        PlayerPrefs.DeleteKey(AngleKey);
        PlayerPrefs.DeleteKey(HeightKey);
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
