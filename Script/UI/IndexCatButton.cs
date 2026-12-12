using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class IndexCatButton : MonoBehaviour
{
    private int character_rarity = 0;
    private string character_code = "000";
    public CatIndexCanvas CIC;
    [SerializeField] private KiButton btn;
    [SerializeField] private GameObject lock_icon;
    // Start is called before the first frame update
    void Start()
    {
        SetKiBtn();
        btn.onClick.AddListener(ShowCharacter);
    }

    private void ShowCharacter()
    {
        // 把稀有度一并回传：过滤结果里不同稀有度的角色会混在同一个列表里，
        // 不能再靠页面的当前稀有度去推断点的是哪个角色。
        // 不要再额外调 ShowCertainCharInTire：ShowCertainCharacter 协程末尾会自己切到默认阶，
        // 同一帧再启一条预热协程会抢显示角色、也可能在升级表下完前就把进化按钮算灰。
        CIC.ShowCertainCharacter(character_rarity, character_code);
    }

    public void SetUnlocked(bool unlocked)
    {
        if (lock_icon != null) lock_icon.SetActive(!unlocked);
    }
    public void SetCatHead(Sprite s) => btn.SetCover(s);
    public void SetCharacterCode(int rality, string code)
    {
        SetKiBtn();
        btn.SetOutfit(KiOutfit.Border, rality + 1);
        character_rarity = rality;
        character_code = code;
    }
    private void SetKiBtn()
    {
        if(btn==null) btn=GetComponent<KiButton>();
    }
}
