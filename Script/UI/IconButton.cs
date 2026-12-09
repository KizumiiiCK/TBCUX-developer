using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class IconButton : MonoBehaviour
{
    private string ability_name_code;
    private string ability_description_code;
    private object probability=null;
    private object duration=null;
    private object intensity=null;
    private object radius=null;
    private object scope=null;
    public void SetDescriptionInfo(string nc, string dc, int p = 0, int d = 0, int i = 0, int radius = 0, int scope = 0)
    {
        ability_name_code = nc;
        ability_description_code = dc;
        probability = p;
        duration = d;
        intensity = i;
        this.radius = radius;
        this.scope = scope;
    }
    public void CallDescription()
    {
        Sprite icon = GetComponent<Image>().sprite;
        IconDescription idp= Instantiate(Resources.Load<GameObject>("UI/IconDescription")).GetComponent<IconDescription>();
        idp.SetFullDescription(icon, ability_name_code, ability_description_code, probability, duration, intensity, radius, scope);
    }
}
