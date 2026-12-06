using System.Reflection;
using HarmonyLib;
using UnityEngine.SceneManagement;
using Zenject;

namespace BiliSaber;

[HarmonyPatch(typeof(GameScenesManager), nameof(GameScenesManager.PushScenes))]
internal static class SongStartPatch
{
    private static readonly Func<LevelScenesTransitionSetupDataSO, GameplayCoreSceneSetupData> GetSetup =
        AccessTools.MethodDelegate<Func<LevelScenesTransitionSetupDataSO, GameplayCoreSceneSetupData>>(
            AccessTools.PropertyGetter(typeof(LevelScenesTransitionSetupDataSO), "gameplayCoreSceneSetupData"));

    internal static event Action<string, string>? SongStarted;

    private static void Prefix(GameScenesManager __instance, ScenesTransitionSetupDataSO scenesTransitionSetupData,
        ref Action<DiContainer>? finishCallback)
    {
        if (ResultsRetryPatch.Active || __instance.isInTransition || SceneManager.GetSceneByName("GameCore").isLoaded) return;
        if (scenesTransitionSetupData is not (StandardLevelScenesTransitionSetupDataSO or
            MissionLevelScenesTransitionSetupDataSO or MultiplayerLevelScenesTransitionSetupDataSO)) return;

        var level = GetSetup((LevelScenesTransitionSetupDataSO)scenesTransitionSetupData)?.beatmapLevel;
        if (level == null || string.IsNullOrWhiteSpace(level.songName)) return;
        var originalCallback = finishCallback;
        finishCallback = container =>
        {
            originalCallback?.Invoke(container);
            SongStarted?.Invoke(level.songName, level.levelID);
        };
    }
}

[HarmonyPatch]
internal static class ResultsRetryPatch
{
    internal static bool Active { get; private set; }

    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(SoloFreePlayFlowCoordinator), "HandleResultsViewControllerRestartButtonPressed");
        yield return AccessTools.DeclaredMethod(typeof(PartyFreePlayFlowCoordinator), "HandleResultsViewControllerRestartButtonPressed");
        yield return AccessTools.DeclaredMethod(typeof(CampaignFlowCoordinator), "HandleMissionResultsViewControllerRetryButtonPressed");
    }

    // Results retries also push a scene from the menu. In-game retries replace the scene.
    private static void Prefix(out bool __state)
    {
        __state = Active;
        Active = true;
    }

    private static void Finalizer(bool __state) => Active = __state;
}
