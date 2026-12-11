using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

public class UserUploadAccountPage : MonoBehaviour
{
    private const string UserTable = "user_accounts";
    private const string BontiquePurchaseTable = "bontique_purchases";
    private const string AnniversaryBoardTable = "anniversary_board";
    private const string LoadingPagePath = "UI/Pages/loading";

    [Header("Main UI")]
    [SerializeField] private TMP_Text userIdText;
    [SerializeField] private TMP_Text userNameText;
    [SerializeField] private TMP_InputField transferCodeInput;
    [SerializeField] private TMP_Text infoText;
    [SerializeField] private Button cancelButton;
    [SerializeField] private Button uploadButton;

    [Header("Confirm Popup (Hidden by default)")]
    [SerializeField] private GameObject confirmPopup;
    [SerializeField] private Button confirmYesButton;
    [SerializeField] private Button confirmNoButton;

    [Header("Result")]
    [SerializeField] private GameObject uploadSuccessPage;

    private LoadingPage loadingPage;
    private UserInfoLocalData localUser;
    private DateTime utc8Now;
    private bool isUploading;

    private void Awake()
    {

        if (cancelButton != null) cancelButton.onClick.AddListener(OnCancelClicked);
        if (uploadButton != null) uploadButton.onClick.AddListener(OnUploadClicked);
        if (confirmYesButton != null) confirmYesButton.onClick.AddListener(OnConfirmYesClicked);
        if (confirmNoButton != null) confirmNoButton.onClick.AddListener(OnConfirmNoClicked);

        if (confirmPopup != null) confirmPopup.SetActive(false);
        if (uploadSuccessPage != null) uploadSuccessPage.SetActive(false);
    }

    private void Start()
    {
        if (!UserInfoLocalStore.TryLoad(out localUser) || !UserInfoLocalStore.HasOnlinePid(localUser))
        {
            SetInfo("Failed to read local user save. Upload is unavailable.");
            SetUserDisplay("--------", "--------");
            if (uploadButton != null) uploadButton.interactable = false;
            return;
        }

        SetUserDisplay(localUser.pid, localUser.user_name);
        SetInfo("Enter your transfer key code to upload.");
    }

    private void OnCancelClicked()
    {
        if (isUploading) return;
        Destroy(gameObject);
    }

    private void OnUploadClicked()
    {
        if (isUploading) return;
        if (!UXPref.HasSupabaseConfig)
        {
            SetInfo(SupabaseSettings.MissingConfigHint);
            return;
        }
        if (localUser == null)
        {
            SetInfo("Local user info is invalid. Upload is unavailable.");
            return;
        }

        string transferCode = transferCodeInput != null ? transferCodeInput.text : string.Empty;
        if (!ValidateTransferCode(transferCode, out string error))
        {
            SetInfo(error);
            return;
        }

        if (confirmPopup != null) confirmPopup.SetActive(true);
    }

    private void OnConfirmNoClicked()
    {
        if (confirmPopup != null) confirmPopup.SetActive(false);
    }

    private void OnConfirmYesClicked()
    {
        if (isUploading) return;
        if (confirmPopup != null) confirmPopup.SetActive(false);
        StartCoroutine(UploadFlow());
    }

    private IEnumerator UploadFlow()
    {
        isUploading = true;
        SetButtonsInteractable(false);
        SetInfo("Uploading local save data...");

        string transferCode = transferCodeInput != null ? transferCodeInput.text.Trim() : string.Empty;
        bool finished = false;
        bool allSuccess = false;

        var tasks = new List<LoadingTask>
        {
            new LoadingTask("Fetching world time (UTC+8)...", ExecuteFetchUtc8Task),
            new LoadingTask("Uploading character upgrades...", ExecuteUploadCharacterUpgradesTask),
            new LoadingTask("Uploading stage progress...", ExecuteUploadGameProgressTask),
            new LoadingTask("Uploading reward inventory...", ExecuteUploadRewardInventoryTask),
            new LoadingTask("Uploading enemy meet flags...", ExecuteUploadEnemyMeetTask),
            new LoadingTask("Uploading team selections...", ExecuteUploadTeamSelectionsTask),
            new LoadingTask("Uploading boutique purchases...", ExecuteUploadBontiquePurchasesTask),
            new LoadingTask("Uploading anniversary board...", ExecuteUploadAnniversaryBoardTask),
            new LoadingTask("Updating account transfer metadata...", task => ExecuteUpdateUserAccountTask(task, transferCode)),
        };

        StartLoading(tasks, ok =>
        {
            allSuccess = ok;
            finished = true;
        });

        while (!finished) yield return null;
        CleanupLoading();

        if (!allSuccess)
        {
            SetInfo("Upload did not complete (network failed or canceled). Local data is preserved.");
            isUploading = false;
            SetButtonsInteractable(true);
            yield break;
        }

        if (!DeleteAllLocalSaveFiles())
        {
            SetInfo("Upload succeeded, but local save cleanup failed. Please verify manually.");
            isUploading = false;
            SetButtonsInteractable(true);
            yield break;
        }

        SetInfo("Upload succeeded. Local save data has been removed.");
        if (uploadSuccessPage != null)
        {
            uploadSuccessPage.SetActive(true);
            TMP_Text successText = uploadSuccessPage.transform.GetChild(1).GetComponent<TMP_Text>();
            if (successText != null)
            {
                successText.text = string.Format(
                    successText.text,
                    localUser.pid,
                    transferCode);
            }
        }
        isUploading = false;
    }

    private IEnumerator ExecuteFetchUtc8Task(LoadingTask task)
    {
        if (loadingPage != null) loadingPage.SetDetail("Requesting world time from network APIs...");

        DateTime? result = null;
        yield return WorldTimeService.FetchUtc8DateTime(
            value => result = value,
            detail =>
            {
                if (loadingPage != null) loadingPage.SetDetail(detail);
            });
        if (!result.HasValue)
        {
            task.Success = false;
            if (loadingPage != null) loadingPage.NotifyFailure("Failed to fetch world time.");
            yield break;
        }

        utc8Now = result.Value;
        task.Success = true;
        task.Result = utc8Now;
        if (loadingPage != null) loadingPage.SetDetail($"World time: {utc8Now:yyyy-MM-dd HH:mm:ss}");
    }

    private IEnumerator ExecuteUploadCharacterUpgradesTask(LoadingTask task)
    {
        if (loadingPage != null) loadingPage.SetDetail("Reading and uploading character_upgrades...");

        var dict = GenericSaveSystem.LoadData<Dictionary<string, CharacterUpgradeSave.UpgradeDetails>>(CharacterUpgradeSave.filename)
                   ?? new Dictionary<string, CharacterUpgradeSave.UpgradeDetails>();

        var rows = new List<string>();
        foreach (var kv in dict)
        {
            CharacterUpgradeSave.UpgradeDetails ud = kv.Value ?? new CharacterUpgradeSave.UpgradeDetails();
            bool[] tireUnlocked = NormalizeBoolArray(ud.tire_unlocked, 4);
            if (!tireUnlocked[0]) continue;

            CharacterProficiency proficiency = ud.proficiency ?? new CharacterProficiency();
            int[] proficiencyStack = NormalizeIntArray(proficiency.pro_stack, 4);
            string row = "{"
                + $"\"pid\":\"{JsonEscape(localUser.pid)}\","
                + $"\"character_id\":\"{JsonEscape(kv.Key)}\","
                + $"\"tire_unlocked\":{BoolArrayJson(tireUnlocked)},"
                + $"\"talent_unlocked\":{BoolJson(ud.talent_unlocked)},"
                + $"\"upgraded_level\":{Mathf.Max(0, ud.upgraded_level)},"
                + $"\"plus_level\":{Mathf.Max(0, ud.plus_level)},"
                + $"\"proficiency_level\":{Mathf.Max(0, proficiency.level)},"
                + $"\"proficiency_stack\":{IntArrayJson(proficiencyStack)}"
                + "}";
            rows.Add(row);
        }

        if (rows.Count == 0)
        {
            task.Success = true;
            if (loadingPage != null) loadingPage.SetDetail("No local character_upgrades data. Skipped.");
            yield break;
        }

        bool ok = false;
        yield return Upsert("character_upgrades", $"[{string.Join(",", rows)}]", success => ok = success);
        task.Success = ok;
        if (!ok && loadingPage != null) loadingPage.NotifyFailure("Failed to upload character_upgrades.");
    }

    private IEnumerator ExecuteUploadGameProgressTask(LoadingTask task)
    {
        if (loadingPage != null) loadingPage.SetDetail("Reading and uploading game_progress_sections...");

        GameProgressSave.ChapterClearList[] chapters = GenericSaveSystem.LoadData<GameProgressSave.ChapterClearList[]>(GameProgressSave.filename)
                                                   ?? Array.Empty<GameProgressSave.ChapterClearList>();
        var rows = new List<string>();
        foreach (GameProgressSave.ChapterClearList chapter in chapters)
        {
            if (chapter?.SectionList == null) continue;
            foreach (GameProgressSave.SectionClearList sec in chapter.SectionList)
            {
                if (sec == null) continue;
                string row = "{"
                    + $"\"pid\":\"{JsonEscape(localUser.pid)}\","
                    + $"\"chapter_name\":\"{JsonEscape(chapter.ChapterName)}\","
                    + $"\"section_name\":\"{JsonEscape(sec.SectionName)}\","
                    + $"\"cleared\":{BoolJson(sec.cleared)},"
                    + $"\"reward_gained\":{RewardGainedJson(sec)},"
                    + $"\"clear_times\":{Int2DJson(sec.clear_times)},"
                    + $"\"level_score\":{Int2DJson(sec.level_score)},"
                    + $"\"cleared_teams\":{String2DJson(sec.cleared_teams)},"
                    + $"\"cleared_cannon\":{IntArrayJson(sec.cleared_cannon)}"
                    + "}";
                rows.Add(row);
            }
        }

        if (rows.Count == 0)
        {
            task.Success = true;
            if (loadingPage != null) loadingPage.SetDetail("No local game_progress_sections data. Skipped.");
            yield break;
        }

        bool ok = false;
        yield return Upsert("game_progress_sections", $"[{string.Join(",", rows)}]", success => ok = success);
        task.Success = ok;
        if (!ok && loadingPage != null) loadingPage.NotifyFailure("Failed to upload game_progress_sections.");
    }

    private IEnumerator ExecuteUploadRewardInventoryTask(LoadingTask task)
    {
        if (loadingPage != null) loadingPage.SetDetail("Reading and uploading reward_inventory as one int[] row...");

        int expectedLength = RewardingSystem.ExpectedInventoryLength;
        int[] localAmounts = GenericSaveSystem.LoadData<int[]>(RewardingSystem.filename) ?? new int[expectedLength];
        int[] amounts;
        if (localAmounts.Length == expectedLength)
        {
            amounts = localAmounts;
        }
        else
        {
            // Normalize legacy/corrupted lengths to current reward table size.
            amounts = new int[expectedLength];
            Array.Copy(localAmounts, amounts, Mathf.Min(localAmounts.Length, expectedLength));
        }

        string row = "{"
            + $"\"pid\":\"{JsonEscape(localUser.pid)}\","
            + $"\"amounts\":{IntArrayJson(amounts)}"
            + "}";

        bool ok = false;
        yield return Upsert("reward_inventory", $"[{row}]", success => ok = success);
        task.Success = ok;
        if (!ok && loadingPage != null) loadingPage.NotifyFailure("Failed to upload reward_inventory.");
    }

    private IEnumerator ExecuteUploadEnemyMeetTask(LoadingTask task)
    {
        if (loadingPage != null) loadingPage.SetDetail("Reading and uploading enemy_meet as one bool[1000] row...");

        bool[] metFlags = EnemyMeetSave.GetData();
        if (metFlags == null || metFlags.Length == 0)
        {
            task.Success = true;
            if (loadingPage != null) loadingPage.SetDetail("No local enemy_meet data. Skipped.");
            yield break;
        }

        string row = "{"
            + $"\"pid\":\"{JsonEscape(localUser.pid)}\","
            + $"\"met_flags\":{BoolArrayJson(metFlags)}"
            + "}";

        bool ok = false;
        yield return Upsert("enemy_meet", $"[{row}]", success => ok = success);
        task.Success = ok;
        if (!ok && loadingPage != null) loadingPage.NotifyFailure("Failed to upload enemy_meet.");
    }

    private IEnumerator ExecuteUploadTeamSelectionsTask(LoadingTask task)
    {
        if (loadingPage != null) loadingPage.SetDetail("Reading and uploading team_selections (with team_name)...");

        string[,] selections = SelectionsSave.GetAll();
        var rows = new List<string>();

        for (int i = 0; i < SelectionsSave.TeamNum; i++)
        {
            var slots = new string[SelectionsSave.SIZE];
            for (int j = 0; j < SelectionsSave.SIZE; j++)
                slots[j] = selections[i, j];

            string teamName = TeamNameSave.GetTeamNameOrDefault(i);
            string row = "{"
                + $"\"pid\":\"{JsonEscape(localUser.pid)}\","
                + $"\"team_index\":{i},"
                + $"\"team_name\":\"{JsonEscape(teamName)}\","
                + $"\"slots\":{StringArrayJson(slots)}"
                + "}";
            rows.Add(row);
        }

        if (rows.Count == 0)
        {
            task.Success = true;
            if (loadingPage != null) loadingPage.SetDetail("No local team_selections data. Skipped.");
            yield break;
        }

        bool ok = false;
        yield return Upsert("team_selections", $"[{string.Join(",", rows)}]", success => ok = success);
        task.Success = ok;
        if (!ok && loadingPage != null) loadingPage.NotifyFailure("Failed to upload team_selections.");
    }

    private IEnumerator ExecuteUploadBontiquePurchasesTask(LoadingTask task)
    {
        if (loadingPage != null) loadingPage.SetDetail("Reading and uploading bontique_purchases...");

        bool cleared = false;
        yield return DeleteRowsByPid(BontiquePurchaseTable, success => cleared = success);
        if (!cleared)
        {
            task.Success = false;
            if (loadingPage != null) loadingPage.NotifyFailure("Failed to clear bontique_purchases.");
            yield break;
        }

        List<BontiquePurchaseEntry> entries = BontiquePurchaseSave.GetAll();
        var rows = new List<string>();
        for (int i = 0; i < entries.Count; i++)
        {
            BontiquePurchaseEntry entry = entries[i];
            if (entry == null || string.IsNullOrWhiteSpace(entry.bid)) continue;

            string row = "{"
                + $"\"pid\":\"{JsonEscape(localUser.pid)}\","
                + $"\"bid\":\"{JsonEscape(entry.bid)}\","
                + $"\"first_purchase_date\":\"{JsonEscape(entry.firstPurchaseDate.ToString("o", CultureInfo.InvariantCulture))}\","
                + $"\"purchase_count\":{Mathf.Max(0, entry.purchaseCount)}"
                + "}";
            rows.Add(row);
        }

        if (rows.Count == 0)
        {
            task.Success = true;
            if (loadingPage != null) loadingPage.SetDetail("No local bontique_purchases data. Remote table cleared.");
            yield break;
        }

        bool ok = false;
        yield return Upsert(BontiquePurchaseTable, $"[{string.Join(",", rows)}]", success => ok = success);
        task.Success = ok;
        if (!ok && loadingPage != null) loadingPage.NotifyFailure("Failed to upload bontique_purchases.");
    }

    /// <summary>
    /// 周年庆棋盘：4 个 long 位掩码，和 reward_inventory / enemy_meet 一样压成一行数组。
    /// 活动没开或玩家没点过棋盘时本地没有存档文件，直接跳过——不要传一盘空棋盘上去，
    /// 那会在远端建一行，让继承方凭空得到一个已初始化的棋盘。
    /// </summary>
    private IEnumerator ExecuteUploadAnniversaryBoardTask(LoadingTask task)
    {
        if (loadingPage != null) loadingPage.SetDetail("Reading and uploading anniversary_board as one bigint[4] row...");

        long[] masks = FirstAnniversarySave.GetRawData();
        if (masks == null || masks.Length == 0)
        {
            task.Success = true;
            if (loadingPage != null) loadingPage.SetDetail("No local anniversary_board data. Skipped.");
            yield break;
        }

        string row = "{"
            + $"\"pid\":\"{JsonEscape(localUser.pid)}\","
            + $"\"masks\":{LongArrayJson(masks)}"
            + "}";

        bool ok = false;
        yield return Upsert(AnniversaryBoardTable, $"[{row}]", success => ok = success);
        task.Success = ok;
        if (!ok && loadingPage != null) loadingPage.NotifyFailure("Failed to upload anniversary_board.");
    }

    private IEnumerator ExecuteUpdateUserAccountTask(LoadingTask task, string transferCode)
    {
        if (loadingPage != null) loadingPage.SetDetail("Updating user_accounts transfer metadata and check-in state...");

        if (utc8Now == DateTime.MinValue)
        {
            task.Success = false;
            if (loadingPage != null) loadingPage.NotifyFailure("World time is empty. Cannot update user account.");
            yield break;
        }

        // 连签状态随账号一起带走。没签到时传 null，而不是空字符串（timestamptz 列不收 ""）。
        string checkinDateJson = string.IsNullOrWhiteSpace(localUser.last_checkin_date)
            ? "null"
            : "\"" + JsonEscape(localUser.last_checkin_date) + "\"";
        string patchUrl = $"{UXPref.SupabaseUrl}/rest/v1/{UserTable}?pid=eq.{UnityWebRequest.EscapeURL(localUser.pid)}";
        string json = "{"
            + $"\"transfer_code\":\"{JsonEscape(transferCode)}\","
            + "\"device_code\":\"\","
            + $"\"last_update\":\"{JsonEscape(utc8Now.ToString("o", CultureInfo.InvariantCulture))}\","
            + $"\"last_checkin_date\":{checkinDateJson},"
            + $"\"consecutive_days\":{Mathf.Max(0, localUser.consecutive_days)}"
            + "}";

        byte[] bodyRaw = Encoding.UTF8.GetBytes(json);
        using (UnityWebRequest request = new UnityWebRequest(patchUrl, "PATCH"))
        {
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            SupabaseSettings.ApplyRequestHeaders(request);
            request.SetRequestHeader("Prefer", "return=representation");

            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                task.Success = false;
                if (loadingPage != null)
                {
                    loadingPage.SetDetail(request.error + " - " + request.downloadHandler.text);
                    loadingPage.NotifyFailure("Failed to update user_accounts.");
                }
                yield break;
            }
        }

        task.Success = true;
    }

    private IEnumerator Upsert(string table, string jsonArray, Action<bool> onDone)
    {
        string url = $"{UXPref.SupabaseUrl}/rest/v1/{table}";
        byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonArray);

        using (UnityWebRequest request = new UnityWebRequest(url, "POST"))
        {
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.timeout = 25;
            request.SetRequestHeader("Content-Type", "application/json");
            SupabaseSettings.ApplyRequestHeaders(request);
            request.SetRequestHeader("Prefer", "resolution=merge-duplicates");

            yield return request.SendWebRequest();
            bool success = request.result == UnityWebRequest.Result.Success;
            if (!success && loadingPage != null)
            {
                loadingPage.SetDetail($"[{table}] {request.error} - {request.downloadHandler.text}");
            }
            onDone?.Invoke(success);
        }
    }

    private IEnumerator DeleteRowsByPid(string table, Action<bool> onDone)
    {
        string url = $"{UXPref.SupabaseUrl}/rest/v1/{table}?pid=eq.{UnityWebRequest.EscapeURL(localUser.pid)}";
        using (UnityWebRequest request = new UnityWebRequest(url, "DELETE"))
        {
            request.downloadHandler = new DownloadHandlerBuffer();
            request.timeout = 25;
            SupabaseSettings.ApplyRequestHeaders(request);
            request.SetRequestHeader("Prefer", "return=minimal");

            yield return request.SendWebRequest();
            bool success = request.result == UnityWebRequest.Result.Success;
            if (!success && loadingPage != null)
            {
                loadingPage.SetDetail($"[{table}] {request.error} - {request.downloadHandler.text}");
            }
            onDone?.Invoke(success);
        }
    }

    private static bool ValidateTransferCode(string code, out string error)
    {
        return TransferCodeRules.Validate(code, out error);
    }

    private bool DeleteAllLocalSaveFiles()
    {
        bool ok = true;
        string dir = Application.persistentDataPath;

        try
        {
            if (Directory.Exists(dir))
            {
                string[] files = Directory.GetFiles(dir, "*" + GenericSaveSystem.FirmEnding);
                for (int i = 0; i < files.Length; i++)
                {
                    try { File.Delete(files[i]); }
                    catch (Exception e)
                    {
                        ok = false;
                        Debug.LogError($"[UserUploadAccountPage] Failed to delete save file: {e.Message}");
                    }
                }
            }
        }
        catch (Exception e)
        {
            ok = false;
            Debug.LogError($"[UserUploadAccountPage] Failed to enumerate save files: {e.Message}");
        }

        try
        {
            if (File.Exists(UserInfoLocalStore.FilePath))
                File.Delete(UserInfoLocalStore.FilePath);
        }
        catch (Exception e)
        {
            ok = false;
            Debug.LogError($"[UserUploadAccountPage] Failed to delete user info file: {e.Message}");
        }

        return ok;
    }

    private void SetUserDisplay(string pid, string userName)
    {
        if (userIdText != null) userIdText.text = "User ID: " + (pid ?? string.Empty);
        if (userNameText != null) userNameText.text = userName ?? string.Empty;
    }

    private void SetInfo(string text)
    {
        if (infoText != null) infoText.text = text ?? string.Empty;
    }

    private void SetButtonsInteractable(bool interactable)
    {
        if (cancelButton != null) cancelButton.interactable = interactable;
        if (uploadButton != null) uploadButton.interactable = interactable;
        if (confirmYesButton != null) confirmYesButton.interactable = interactable;
        if (confirmNoButton != null) confirmNoButton.interactable = interactable;
    }

    private static string BoolJson(bool v) => v ? "true" : "false";

    private static string BoolArrayJson(bool[] arr)
    {
        if (arr == null) return "[]";
        var sb = new StringBuilder("[");
        for (int i = 0; i < arr.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(arr[i] ? "true" : "false");
        }
        sb.Append(']');
        return sb.ToString();
    }

    /// <summary>
    /// 写成 Postgres 数组字面量，而不是 JSON 嵌套数组。
    /// json_to_recordset 能把 [[1,2]] 收成 integer[]，但 [[true,false]] 收成 boolean[] 会直接 400，
    /// 整批 game_progress_sections 一起失败。{{true,false},{false,true}} 才是 boolean[] 的输入格式。
    /// 旧的一维标记包成一行，避免上传空数组把云端已经领过的标记冲掉。
    /// </summary>
    private static string RewardGainedJson(GameProgressSave.SectionClearList sec)
    {
        if (sec?.reward_gained_by_diff != null)
            return Bool2DLiteral(sec.reward_gained_by_diff);
        if (sec?.reward_gained == null || sec.reward_gained.Length == 0) return "\"{}\"";
        return BoolRowLiteral(sec.reward_gained);
    }

    private static string Bool2DLiteral(bool[,] arr)
    {
        if (arr == null || arr.GetLength(0) == 0 || arr.GetLength(1) == 0) return "\"{}\"";
        int d0 = arr.GetLength(0);
        int d1 = arr.GetLength(1);
        var sb = new StringBuilder("\"{");
        for (int i = 0; i < d0; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append('{');
            for (int j = 0; j < d1; j++)
            {
                if (j > 0) sb.Append(',');
                sb.Append(arr[i, j] ? "true" : "false");
            }
            sb.Append('}');
        }
        sb.Append("}\"");
        return sb.ToString();
    }

    private static string BoolRowLiteral(bool[] arr)
    {
        var sb = new StringBuilder("\"{{");
        for (int i = 0; i < arr.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(arr[i] ? "true" : "false");
        }
        sb.Append("}}\"");
        return sb.ToString();
    }

    private static string IntArrayJson(int[] arr)
    {
        if (arr == null) return "[]";
        var sb = new StringBuilder("[");
        for (int i = 0; i < arr.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(arr[i]);
        }
        sb.Append(']');
        return sb.ToString();
    }

    /// <summary>
    /// long[] 专用，不能复用 IntArrayJson：周年庆棋盘用 1L &lt;&lt; index 存 64 格，
    /// 第 64 格就是符号位，整盘点亮时值是 -1，走 int 会溢出。
    /// 用 InvariantCulture 是因为负号在某些区域设置下不是 '-'。
    /// </summary>
    private static string LongArrayJson(long[] arr)
    {
        if (arr == null) return "[]";
        var sb = new StringBuilder("[");
        for (int i = 0; i < arr.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(arr[i].ToString(CultureInfo.InvariantCulture));
        }
        sb.Append(']');
        return sb.ToString();
    }

    private static bool[] NormalizeBoolArray(bool[] arr, int expectedLength)
    {
        bool[] normalized = new bool[Mathf.Max(1, expectedLength)];
        if (arr != null && arr.Length > 0)
        {
            Array.Copy(arr, normalized, Mathf.Min(arr.Length, normalized.Length));
        }
        return normalized;
    }

    private static int[] NormalizeIntArray(int[] arr, int expectedLength)
    {
        int[] normalized = new int[Mathf.Max(0, expectedLength)];
        if (arr == null || arr.Length == 0) return normalized;
        int copyLength = Mathf.Min(arr.Length, normalized.Length);
        for (int i = 0; i < copyLength; i++)
        {
            normalized[i] = Mathf.Max(0, arr[i]);
        }
        return normalized;
    }

    private static string StringArrayJson(string[] arr)
    {
        if (arr == null) return "[]";
        var sb = new StringBuilder("[");
        for (int i = 0; i < arr.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append('"').Append(JsonEscape(arr[i] ?? string.Empty)).Append('"');
        }
        sb.Append(']');
        return sb.ToString();
    }

    private static string Int2DJson(int[,] arr)
    {
        if (arr == null) return "[]";
        int d0 = arr.GetLength(0);
        int d1 = arr.GetLength(1);
        var sb = new StringBuilder("[");
        for (int i = 0; i < d0; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append('[');
            for (int j = 0; j < d1; j++)
            {
                if (j > 0) sb.Append(',');
                sb.Append(arr[i, j]);
            }
            sb.Append(']');
        }
        sb.Append(']');
        return sb.ToString();
    }

    private static string String2DJson(string[,] arr)
    {
        if (arr == null) return "[]";
        int d0 = arr.GetLength(0);
        int d1 = arr.GetLength(1);
        var sb = new StringBuilder("[");
        for (int i = 0; i < d0; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append('[');
            for (int j = 0; j < d1; j++)
            {
                if (j > 0) sb.Append(',');
                sb.Append('"').Append(JsonEscape(arr[i, j] ?? string.Empty)).Append('"');
            }
            sb.Append(']');
        }
        sb.Append(']');
        return sb.ToString();
    }

    private static string JsonEscape(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    private void StartLoading(List<LoadingTask> tasks, Action<bool> onComplete)
    {
        GameObject prefab = Resources.Load<GameObject>(LoadingPagePath);
        if (prefab == null)
        {
            onComplete?.Invoke(false);
            return;
        }

        GameObject obj = Instantiate(prefab);
        loadingPage = obj.GetComponent<LoadingPage>();
        if (loadingPage == null)
        {
            Destroy(obj);
            onComplete?.Invoke(false);
            return;
        }

        loadingPage.Initialize(tasks, onComplete);
    }

    private void CleanupLoading()
    {
        if (loadingPage == null) return;
        Destroy(loadingPage.gameObject);
        loadingPage = null;
    }
}
