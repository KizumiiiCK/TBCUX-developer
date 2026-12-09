using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class IconDescription : MonoBehaviour
{
    [SerializeField] private Image iconA;
    [SerializeField] private TMP_Text nameA;
    [SerializeField] private TMP_Text descriptionA;
    [SerializeField] private Button quitBtn;
    // Start is called before the first frame update
    void Start()
    {
        quitBtn.onClick.AddListener(delegate { Destroy(gameObject); });
    }
    public void SetFullDescription(Sprite icon, string namecode, string descriptioncode, object p = null, object d = null, object i = null, object radius = null, object scope = null)
    {
        iconA.sprite = EAIconResolver.LoadByNameCode(namecode);
        LocalizationHelper.GetLocalizedText(UXPref.Localized_Descriptions, namecode,
            localizedText => nameA.text = localizedText ?? namecode);
        string description_format = string.Empty;
        string description_final = string.Empty;
        LocalizationHelper.GetLocalizedText(UXPref.Localized_Descriptions, descriptioncode,
            localizedText => {
                description_format = localizedText ?? descriptioncode;
                string redP = $"<color=#FF3030>{p}</color>";
                string redD = $"<color=#FF3030>{d}</color>";
                string redI = $"<color=#FF3030>{i}</color>";
                string redRadius = $"<color=#FF3030>{radius ?? 0}</color>";
                string redScope = $"<color=#FF3030>{ScopeLabel(scope)}</color>";
                try
                {
                    description_final = string.Format(description_format, redP, redD, redI, redRadius, redScope);
                }
                catch
                {
                    description_final = description_format;
                }
                descriptionA.text = description_final;
            });
    }

    /// <summary>
    /// scope 在文案里不显示数字。语言只看 PlayerPrefs 的 Lang：0 中文，1 英文，2 日文。
    /// 0 默认，1 友方，2 敌方，3 双方。
    /// </summary>
    public static string ScopeLabel(object scope)
    {
        int value = 0;
        if (scope is int number) value = number;
        else if (scope != null) int.TryParse(scope.ToString(), out value);

        int lang = PlayerPrefs.GetInt(UXPref.LANG, 0);
        switch (value)
        {
            case 0:
                return lang == 0 ? "默认" : lang == 2 ? "デフォルト" : "Default";
            case 1:
                return lang == 0 ? "友方" : lang == 2 ? "味方" : "Allies";
            case 2:
                return lang == 0 ? "敌方" : lang == 2 ? "敵" : "Enemies";
            case 3:
                return lang == 0 ? "双方" : lang == 2 ? "両方" : "Both";
            default:
                return value.ToString();
        }
    }
}
