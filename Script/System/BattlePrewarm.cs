using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Derives the full Addressables asset set a battle needs, so it can be downloaded before the
/// battle scene is entered instead of being blocked on mid-frame.
///
/// This is possible because <see cref="LevelData"/> is fully declarative: background id, base
/// image, combat effects and the enemy summon table are all statically enumerable. The player's
/// team comes from <see cref="SelectionsSave"/>. Nothing here needs the battle scene to be live.
///
/// Note LevelData itself is still a Resources asset (baked into the build, no download), so it can
/// be read immediately; the Addressables content it points at is what needs prewarming.
/// </summary>
public static class BattlePrewarm
{
    // Mirrors CharacterVisualLoader.DecryptCharacterFiles + BuildExtraAnimIndices.
    private static readonly string[] BaseMaanims = { "walk", "idle", "attack", "kb" };
    private static readonly string[] ExtraMaanims = { "p", "in", "dive", "out" };

    /// <summary>Address of the LevelData asset for the pref-selected level.</summary>
    public static string GetLevelDataAddress(string chapterName, string sectionName, int diff, int levelNum)
        => $"LevelData/LevelEnemyData/{chapterName}/{sectionName}/dif{diff}/{levelNum}";

    /// <summary>
    /// Prewarms the battle described by the current PlayerPrefs selection, using the saved team.
    /// This mirrors how LevelController reads its own inputs (LoadLevelInfoFromPref +
    /// SelectionsSave.GetRow), so what gets prewarmed matches what the scene will ask for.
    /// </summary>
    public static IEnumerator PrewarmCurrentBattleRoutine(
        System.Action<float, string> onProgress = null,
        System.Action<LevelData> onLevelDataResolved = null)
    {
        string chapterName = PlayerPrefs.GetString(UXPref.ChapterName, UXPref.DefaultChapterName);
        string sectionName = PlayerPrefs.GetString(UXPref.SectionName);
        int diff = PlayerPrefs.GetInt(UXPref.Difficulty);
        int levelNum = PlayerPrefs.GetInt(UXPref.LevelNum);
        string[] team = SelectionsSave.GetRow(PlayerPrefs.GetInt(SelectionsSave.pref_teamnum, 0));

        yield return PrewarmBattleRoutine(
            chapterName, sectionName, diff, levelNum, team, onProgress, onLevelDataResolved);
    }

    /// <summary>
    /// Runs the whole battle prewarm: resolve LevelData, then everything it references.
    /// Yield this from a LoadingPage task before switching to the battle scene.
    /// </summary>
    public static IEnumerator PrewarmBattleRoutine(
        string chapterName,
        string sectionName,
        int diff,
        int levelNum,
        string[] teamCodes,
        System.Action<float, string> onProgress = null,
        System.Action<LevelData> onLevelDataResolved = null)
    {
        if (!BundledAddressables.IsReady) yield return BundledAddressables.InitializeRoutine();

        // Stage 1 - LevelData. This one still lives under Resources/, which is baked into the WebGL
        // build and therefore already in memory - no download needed. Reading it here (rather than
        // in the battle scene) is what lets us enumerate everything else up front.
        string levelAddress = GetLevelDataAddress(chapterName, sectionName, diff, levelNum);
        onProgress?.Invoke(0.02f, "Reading level data...");
        LevelData ld = Resources.Load<LevelData>(levelAddress);
        onLevelDataResolved?.Invoke(ld);
        if (ld == null)
        {
            // Caller decides how to surface this; LoadingPage will fail the task.
            Debug.LogError($"[BattlePrewarm] LevelData not found at Resources/'{levelAddress}'.");
            yield break;
        }

        // Stage 2 - every Addressable the level references (unit visuals + CharacterData).
        // FS / fs replace deployer slots outright, so resolve the lineup the battle will actually
        // deploy before anything is queued.
        teamCodes = ResolveEffectiveTeam(ld, teamCodes);
        var stage2 = BuildBattleList(ld, teamCodes);
        yield return BundledAddressables.PrewarmRoutine(stage2,
            (p, label) => onProgress?.Invoke(0.02f + p * 0.95f, label));

        // Stage 3 - prefabs / extra units spawned by UnitSpawningPassive
        // (ProjectileLauncher, Summoner, ChangePhase). CharacterData (and talent) is resident
        // after stage 2, so ability payloads can be read.
        var stage3 = new BundledAddressables.PrewarmList();
        CollectSpawnAssetsFromBattle(ld, teamCodes, stage3);
        if (stage3.Count > 0)
        {
            yield return BundledAddressables.PrewarmRoutine(stage3,
                (p, label) => onProgress?.Invoke(0.97f + p * 0.03f, label));
        }
        else
        {
            onProgress?.Invoke(1f, "Ready");
        }
    }

    /// <summary>Resources-relative path of the LevelData asset (not an Addressables address).</summary>
    public static LevelData LoadLevelData(string chapterName, string sectionName, int diff, int levelNum)
        => Resources.Load<LevelData>(GetLevelDataAddress(chapterName, sectionName, diff, levelNum));

    /// <summary>
    /// Applies the level's FS / fs slot overrides to the saved team, the same way
    /// <see cref="LevelController.SetupCatDeployers"/> does before it builds the deployers.
    ///
    /// Those two restrictions swap units into deployer slots regardless of what the player picked, so
    /// prewarming the saved row would download a team the battle never deploys and miss every unit it
    /// does. FS covers all 13 slots, fs only the 3 guest slots; slots it leaves alone keep the
    /// player's own choice, which is why the override is applied to the saved row instead of
    /// replacing it.
    /// </summary>
    public static string[] ResolveEffectiveTeam(LevelData ld, string[] teamCodes)
    {
        if (ld == null) return teamCodes;

        LevelRestrictionHelper.RestrictionRules rules = LevelRestrictionHelper.Parse(ld.Restriction);
        if (!LevelRestrictionHelper.HasForcedSlots(rules)) return teamCodes;

        // TryApplyForcedSlots writes through when the array is already slot-sized, so copy first
        // rather than editing the caller's row.
        string[] effective = teamCodes == null ? null : (string[])teamCodes.Clone();
        LevelRestrictionHelper.TryApplyForcedSlots(rules, ref effective);
        return effective;
    }

    /// <summary>
    /// Queues every address a battle reads synchronously: level scenery, the player's team,
    /// PU protect units, and every enemy in the summon table.
    /// </summary>
    public static BundledAddressables.PrewarmList BuildBattleList(LevelData ld, string[] teamCodes)
    {
        var list = new BundledAddressables.PrewarmList();
        AddLevelScenery(list, ld);
        AddTeam(list, teamCodes);
        AddEnemies(list, ld);
        AddProtectUnits(list, ld);
        AddSharedBattleAssets(list);
        return list;
    }

    /// <summary>Background, doge base sprite and combat effect prefabs (LevelController.SetupMapAndBases).</summary>
    private static void AddLevelScenery(BundledAddressables.PrewarmList list, LevelData ld)
    {
        if (ld == null) return;

        // LevelController.cs:406 -> BackgroundInitializer.UpdateMaterialProperties
        list.Add<Sprite>($"Background/Maps/{ld.BackgroundID}");

        // LevelController.cs:429
        list.Add<Sprite>($"Units/DogeBases/{ld.BaseImageID}");

        // LevelController.cs:458
        if (ld.CombatEffect != null)
        {
            for (int i = 0; i < ld.CombatEffect.Length; i++)
                list.Add<GameObject>($"Background/CombatEffects/{ld.CombatEffect[i]}");
        }

        // BGM per summoner phase (LevelEnemySummoner.SetChangeBGM -> BGMTool).
        // The field holds a logical id ("002"); BGMTool normalizes it to the catalog address.
        if (ld.enemySummoners != null)
        {
            for (int i = 0; i < ld.enemySummoners.Length; i++)
            {
                string bgm = BGMTool.NormalizeBgmAddress(ld.enemySummoners[i]?.bgm);
                if (!string.IsNullOrEmpty(bgm)) list.Add<AudioClip>(bgm);
            }
        }
    }

    /// <summary>The 13 deployer slots (10 main + 3 guest) from the saved team row.</summary>
    private static void AddTeam(BundledAddressables.PrewarmList list, string[] teamCodes)
    {
        if (teamCodes == null) return;
        for (int i = 0; i < teamCodes.Length; i++) AddUnitByCode(list, teamCodes[i]);
    }

    /// <summary>
    /// PU 保护目标不在编队里，但开局 <see cref="LevelProtectUnitSummoner.Configure"/> 会立刻
    /// LoadData / Decrypt，所以必须进 stage 2。
    /// </summary>
    private static void AddProtectUnits(BundledAddressables.PrewarmList list, LevelData ld)
    {
        ForEachProtectUnitCode(ld, code => AddUnitByCode(list, code));
    }

    private static void ForEachProtectUnitCode(LevelData ld, System.Action<string> add)
    {
        if (ld == null || add == null) return;
        LevelRestrictionHelper.RestrictionRules rules = LevelRestrictionHelper.Parse(ld.Restriction);
        IReadOnlyList<string> values = LevelRestrictionHelper.GetProtectUnitValues(rules);
        for (int i = 0; i < values.Count; i++)
        {
            if (!LevelRestrictionHelper.TryParseProtectUnitValue(values[i], out string code, out _, out _)) continue;
            if (!string.IsNullOrEmpty(code)) add(code);
        }
    }

    /// <summary>Every distinct enemy in the summon table, plus the shared enemy unit prefab.</summary>
    private static void AddEnemies(BundledAddressables.PrewarmList list, LevelData ld)
    {
        if (ld?.enemySummoners == null) return;

        // LevelEnemySummoner.cs:91
        list.Add<GameObject>("Units/Enemy Units/enemyunit");

        var seen = new HashSet<string>();
        for (int i = 0; i < ld.enemySummoners.Length; i++)
        {
            EnemySummonInfo[] infos = ld.enemySummoners[i]?.enemySummonInfos;
            if (infos == null) continue;

            for (int j = 0; j < infos.Length; j++)
            {
                string id = infos[j]?.enemyID;
                if (string.IsNullOrEmpty(id) || !seen.Add(id)) continue;
                AddUnit(list, false, id);
            }
        }
    }

    /// <summary>Prefabs and audio every battle touches regardless of level.</summary>
    private static void AddSharedBattleAssets(BundledAddressables.PrewarmList list)
    {
        // CharacterSummoner.cs:41-46 - the cat unit shell prefab.
        list.Add<GameObject>("Units/Cat Units/catunit");

        // Wave / surge attacks spawn these from combat callbacks (CharacterCombat.cs:421,430).
        // They fire mid-frame from attack logic and cannot be coroutines, so they must be resident.
        list.Add<GameObject>("Units/Cat Units/waveunit");
        list.Add<GameObject>("Units/Enemy Units/waveunit");
        list.Add<GameObject>("Units/Cat Units/surgeunit");
        list.Add<GameObject>("Units/Enemy Units/surgeunit");

        // EffectManager.GetOrCreateEffectSoundPlayer routes every SE AudioSource through the shared
        // mixer's SE group. It runs from mid-frame combat callbacks, so the mixer must be resident.
        list.Add<UnityEngine.Audio.AudioMixer>(GameAudioMixer.Address);

        AddPlayerBaseAssets(list);
    }

    /// <summary>
    /// Queues assets spawned by <see cref="UnitSpawningPassive"/> on the team, PU targets and enemy table.
    /// Call after their CharacterData has been prewarmed so LoadSync can read abilities.
    /// 编队单位若已解锁本能，先叠到副本上再扫能力，否则本能追加的炮弹 / 召唤不会进预热。
    /// </summary>
    public static void CollectSpawnAssetsFromBattle(
        LevelData ld,
        string[] teamCodes,
        BundledAddressables.PrewarmList list)
    {
        if (list == null) return;

        if (teamCodes != null)
        {
            for (int i = 0; i < teamCodes.Length; i++)
            {
                if (!CharacterPlacer.TryParse(teamCodes[i], true, out UnitIdentity identity) || !identity.IsValid) continue;
                CollectSpawnAssetsFromUnit(identity.AssetIsCat, identity.CharacterCode, list, applyTalentIfUnlocked: true);
            }
        }

        ForEachProtectUnitCode(ld, code =>
        {
            if (!CharacterPlacer.TryParse(code, true, out UnitIdentity identity) || !identity.IsValid) return;
            CollectSpawnAssetsFromUnit(identity.AssetIsCat, identity.CharacterCode, list, applyTalentIfUnlocked: false);
        });

        if (ld?.enemySummoners == null) return;
        var seenEnemies = new HashSet<string>();
        for (int i = 0; i < ld.enemySummoners.Length; i++)
        {
            EnemySummonInfo[] infos = ld.enemySummoners[i]?.enemySummonInfos;
            if (infos == null) continue;

            for (int j = 0; j < infos.Length; j++)
            {
                string id = infos[j]?.enemyID;
                if (string.IsNullOrEmpty(id) || !seenEnemies.Add(id)) continue;
                CollectSpawnAssetsFromUnit(false, id, list, applyTalentIfUnlocked: false);
            }
        }
    }

    private static void CollectSpawnAssetsFromUnit(
        bool cat,
        string characterCode,
        BundledAddressables.PrewarmList list,
        bool applyTalentIfUnlocked)
    {
        if (string.IsNullOrEmpty(characterCode)) return;

        string root = CharacterVisualLoader.GetCharacterLoadPath(cat, characterCode);
        CharacterData data = BundledAddressables.LoadSync<CharacterData>(root + "data");
        CharacterData working = DataForSpawnCollect(cat, characterCode, data, applyTalentIfUnlocked);
        UnitSpawningPassive.CollectSpawnAssetsFromData(working, list, cat, characterCode);
    }

    /// <summary>
    /// 本能叠在 Addressables 缓存本体上会污染资源，所以只在副本上 ApplyTo。
    /// 不调用 <see cref="CharacterUpgradeSave.GetDetails"/> 去探敌方 / PU：缺 id 会建档并写回。
    /// </summary>
    private static CharacterData DataForSpawnCollect(
        bool cat,
        string characterCode,
        CharacterData data,
        bool applyTalentIfUnlocked)
    {
        if (data == null) return null;
        if (!applyTalentIfUnlocked || !cat || !TalentData.CanApplyToForm(characterCode)) return data;
        if (characterCode.Length < 4) return data;

        CharacterUpgradeSave.UpgradeDetails ud;
        try { ud = CharacterUpgradeSave.GetDetails(characterCode.Substring(0, 4)); }
        catch { return data; }
        if (ud == null || !ud.talent_unlocked) return data;

        TalentData talent = TalentData.Load(characterCode);
        if (talent == null) return data;

        CharacterData clone = data.Clone();
        talent.ApplyTo(clone);
        return clone;
    }

    /// <summary>
    /// The player's cat base: skin, decoration and cannon are chosen in the base menu and read from
    /// PlayerPrefs by CatBase.InitializeCharacter, so they are known before the battle starts.
    /// </summary>
    private static void AddPlayerBaseAssets(BundledAddressables.PrewarmList list)
    {
        int numBase = PlayerPrefs.GetInt(UXPref.BASE_BaseNum, 0);
        int numDeco = PlayerPrefs.GetInt(UXPref.BASE_DecorationNum, 0);

        list.Add<Sprite>($"Units/CatBases/base/{numBase}");
        list.Add<Sprite>($"Units/CatBases/decorations/{numDeco}");

        // Only the equipped cannon's head sprite. CatBase.InitializeCharacter reads it synchronously
        // (SetCannonHead -> ApplyCannonHeadImmediate -> LoadSync), so it must be resident or the base
        // renders headless on the first frame.
        //
        // The unit prefab and its effects are deliberately left out: nothing can fire the cannon
        // until it charges (CANNON_CHARGE_TIME = 1350 ChargeCannon ticks, one per frame - ~22s at
        // 60fps, ~45s at 30fps), and CatBase.InitializeCharacter already kicks off LoadCannonUnit
        // asynchronously. Switching cannons mid-battle is covered the same way, behind the 10s
        // CANNON_INSTALL_DURATION animation.
        list.Add<Sprite>($"Units/CatBases/head/{Mathf.Max(0, PlayerPrefs.GetInt(UXPref.BASE_CannonNum, 0))}");
    }

    /// <summary>
    /// Queues one cannon type's full asset set (head, unit prefab, effects).
    /// No longer part of the battle prewarm - <see cref="CatBase.LoadCannonUnit"/> pulls this on
    /// demand during the charge window. Kept for callers that want a cannon resident up front.
    /// </summary>
    public static void AddCannonAssets(BundledAddressables.PrewarmList list, int cannonType)
    {
        string headAddr = $"Units/CatBases/head/{cannonType}";
        string unitAddr = CatBase.GetCannonUnitAddress(cannonType);
        string effFolder = CatBase.GetCannonEffFolder(cannonType);

        if (BundledAddressables.Exists(headAddr, typeof(Sprite))) list.Add<Sprite>(headAddr);
        if (cannonType == CatBase.FrontSpawnCannonNum)
        {
            AddUnit(list, true, CatBase.FrontSpawnUnitCode);
            list.Add<AudioClip>(CatBase.FrontSpawnSoundAddress);
            return;
        }
        if (BundledAddressables.Exists(unitAddr, typeof(GameObject)))
        {
            list.Add<GameObject>(unitAddr);
            list.AddNumbered<GameObject>(effFolder, 16);
        }
    }

    /// <summary>
    /// Resolves a deployer/summon code through the same parser gameplay uses, then queues the
    /// unit's assets. Codes that do not parse are skipped silently (empty slots are normal).
    /// </summary>
    public static void AddUnitByCode(BundledAddressables.PrewarmList list, string code)
    {
        if (string.IsNullOrEmpty(code)) return;
        if (!CharacterPlacer.TryParse(code, true, out UnitIdentity identity) || !identity.IsValid) return;
        AddUnit(list, identity.AssetIsCat, identity.CharacterCode);
    }

    /// <summary>
    /// Queues one unit's full asset set, mirroring CharacterVisualLoader:
    /// data + icon + (UA prefab | sprite/imgcut/mamodel/maanims).
    /// Both animation styles are queued because which one is used depends on flags inside the
    /// CharacterData, which is not loaded yet at list-build time. Absent addresses are skipped by
    /// the prewarm routine, so over-queueing is cheap and safe.
    /// </summary>
    public static void AddUnit(BundledAddressables.PrewarmList list, bool cat, string characterCode)
    {
        if (list == null || string.IsNullOrEmpty(characterCode)) return;

        string root = CharacterVisualLoader.GetCharacterLoadPath(cat, characterCode);

        list.Add<CharacterData>(root + "data");
        if (cat) TalentData.AddToPrewarm(list, characterCode);

        // CharacterPlacer.LoadIcon probes icon_deploy then enemy_icon.
        list.Add<Sprite>(root + "icon_deploy");
        list.Add<Sprite>(root + "enemy_icon");

        // UNITY/Spine animated units use a prefab...
        list.Add<GameObject>(root + "uaunit");

        // ...custom-animated units use the decrypt pack.
        list.Add<Texture2D>(root + "sprite");
        list.Add<TextAsset>(root + "imgcut");
        list.Add<TextAsset>(root + "mamodel");
        for (int i = 0; i < BaseMaanims.Length; i++)
            list.Add<TextAsset>(root + "maanim_" + BaseMaanims[i]);
        for (int i = 0; i < ExtraMaanims.Length; i++)
            list.Add<TextAsset>(root + "maanim_" + ExtraMaanims[i]);
    }
}
