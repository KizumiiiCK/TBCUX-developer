# 角色过滤器（Character Filter）改动计划

> 状态：**PR1 已完成（Phase 1a–1j），待实机验收；PR2 未开始**
> 影响页面：`Script/UI/CatIndexCanvas.cs`（猫图鉴）、`Script/UI/EnemyIndexCanvas.cs`（敌人图鉴）、`Script/UI/EquipCanvas.cs`（编队）
> 文档位置：`Assets/Docs/CharacterFilter-Plan.md`

---

## 目录

- [1. 背景与目标](#1-背景与目标)
- [2. 需求定稿](#2-需求定稿)
- [3. 决策记录](#3-决策记录)
- [4. 过滤判定规格](#4-过滤判定规格)
- [5. 索引资源数据结构](#5-索引资源数据结构)
- [6. 文件清单](#6-文件清单)
- [7. PR1：列表底座重构（行为零变化）](#7-pr1列表底座重构行为零变化)
- [8. PR2：过滤器功能](#8-pr2过滤器功能)
- [9. 风险与回归测试清单](#9-风险与回归测试清单)
- [10. 决策补充（已确认）](#10-决策补充已确认)
- [11. 明确不在本次范围](#11-明确不在本次范围)
- [12. 交付顺序](#12-交付顺序)
- [13. PR1 实施记录](#13-pr1-实施记录)

---

## 1. 背景与目标

### 1.1 需求起点

玩家需要在三个「角色列表」页面里按**能力**检索角色，而不只是按稀有度翻页：

- 「我要找能对红色敌人打出波动攻击的猫」
- 「我要找所有带 Wave 能力的角色，不论稀有度」

### 1.2 顺带要解决的现存问题

调查现有代码时发现三个已经存在的性能缺陷，它们会在加上过滤后被放大数倍，因此本次一并处理：

| 位置 | 现状 | 问题 |
| --- | --- | --- |
| `EquipCanvas.LoadCharatersFromRality` | 每次切稀有度，`for (i=0..999)` 全量 `LoadSync(icon_deploy)`，命中的再逐阶 `LoadSync(icon_deploy)` + `LoadSync(data)` | 单帧内上千次同步加载 |
| `EnemyIndexCanvas.LoadEnemies` | 每次进页 `for (i=2..999)` 做 `Exists` + `LoadSync(icon)` | 单帧内上千次目录查询 |
| `EnemyIndexCanvas` 虚拟化参数 | `headIconColumns = 4`、`headIconPreloadRows = 10` | `SetData` 一次实例化并绑定 100+ 个头像 |

### 1.3 最终目标

1. 三个页面各有一个「过滤器」按钮，打开功能面板，可按 Traits / SubTraits / Career / 能力图标 / 稀有度 / 是否已获得 组合筛选。
2. 过滤逻辑诚实：不会让玩家以为某个形态拥有它实际不具备的能力组合。
3. 列表数据源从「全量同步加载」改为「编辑期索引 + 按需加载 + 分帧绑定」，让多稀有度混排成为可能。

---

## 2. 需求定稿

### 2.1 过滤组

面板展示的内容区间**与 `IndexViewer` 完全一致**，共 5 组，**全部支持多选**：

| 组 | 内容 | 图标 | 备注 |
| --- | --- | --- | --- |
| 稀有度 | Normal / EX / Rare / Super Rare / Uber Rare / Legend Rare / Fan Rare（0~6） | 文字标签 | 仅猫页；敌人页预留接口（未来 e/b/p 分类） |
| Traits | Red / Flt / Blk / Mtl / Ang / Aln / Z / Re / Aku / **None** | `EAIcons/traits/t-0..t-9` | None 也算一种属性 |
| SubTraits | Starred / Colossus / Behemoth / Sage | 猫 `st-0..st-3`；敌 `st-e-0..st-e-3` | 两套图标按页面区分 |
| Career | Warrior / Deffender / Magician / Supporter / Practician | `EAIcons/traits/c-1..c-5` | |
| 能力（EA） | 精英 + DRE + AgainstCareer + Effects + Abilities + 攻击类型抗性 + 效果抗性 | `EAIcons/` 下 `s` / `dre-*` / `ac-*` / `e-*` / `a-*` / `ra-*` / `re-*` | 一个带行列间隔的按钮网格，外套 ScrollRect |

### 2.2 面板控件

| 控件 | 行为 |
| --- | --- |
| 图标按钮 | 开关式。选中 = `Color.white`，未选 = `Color(0.4,0.4,0.4,1)`（沿用 `IndexViewer.LightUpTrait`） |
| `AND / OR` 切换 | 默认 **AND** |
| `unlocked?` Toggle | 独立硬条件（不参与 AND/OR）。默认**关**（= 不限）。编队页强制开且禁用 |
| 命中数 | 实时显示 `命中 N / 总数 M` |
| 确定 | 应用并关闭。**命中 0 时禁用**，**全空时禁用**；与上次完全相同时不禁用，按下等于直接关闭（静默 no-op，不重建列表） |
| 取消 | 丢弃本次编辑，列表不变 |
| 重置 | 恢复默认（= 只选稀有度 0、清空其它组），**不是全清空** |

### 2.3 页面级行为

- 过滤器按钮替代 `CatIndexCanvas` 现有的 `ToggleUnowned_btn`（该按钮及其 4 个序列化字段删除）。
- 首次进页默认只展示稀有度 0，给索引构建留出后台时间。
- 过滤条件存静态变量，**猫（CatIndex + Equip）与敌人（EnemyIndex）各一份**；回到 `BaseCanvas` 时清空。
- 改过滤后默认展示结果首项；因「命中 0 不可应用」，列表不会出现空态。

---

## 3. 决策记录

全部问答结论，按提问编号归档。

| 编号 | 议题 | 结论 |
| --- | --- | --- |
| 1 | 过滤组构成 | 5 组，内容区间与 `IndexViewer` 一致 |
| 2 / P | EA 列表排除规则 | 自动排除 `[EditorBrowsable(Never)]` + 一份 Inspector 可编辑的额外排除列表（默认含 `a:500`、`a:999`、`a:100~103`、`e:0`、`a:0`、`ra:0`） |
| 3 | Traits 含 None；SubTraits 图标区分 | 是；猫 `st-*`、敌 `st-e-*` |
| 4 / C / D / Q | 猫的多阶段判定 | **逐阶严格判定再 OR**：任一候选阶段满足「全部选中条件（AND）/ 任一选中条件（OR）」即命中。候选阶段 = 阶段存在（`upgrade.cost[i-1].method != unavailable` 且 `data` 存在）∩（已拥有 ? `tire_unlocked` : 全部 4 阶） |
| 5 | 切稀有度保留过滤条件 | 是 |
| 6 / G | `unlocked?` 语义 | 独立硬条件，只判「是否已获得」，默认关 |
| 7 / H | 旧 `ToggleUnowned_btn` | 删除（含 `ToggleUnowned_btn` / `ToggleUnowned_image` / `ToggleShowUnowned_sprite` / `ToggleHideUnowned_sprite` 及相关方法），prefab 侧由作者手动清理 |
| 8 | 未解锁敌人按真实数据过滤 | 接受（可能轻微泄漏，影响可忽略） |
| 9 / AE | 结果为空 | 用「命中 0 禁用确定」消灭该状态；默认展示结果首项 |
| 10 | 面板形态 | 功能面板（非 Canvas），`Resources/UI/FunctionalPanels/CharacterFilterBoard.prefab`，仿 `TalentUnlockBoard`：`Instantiate` → `SetParent(transform, false)` → `Initialize(...)` → `Close() = Destroy` |
| 11 | 按钮集合 | 确定 / 取消 / 重置（重置 = 恢复默认） |
| 12 / J / O / AA | 跨页共享 | 静态变量共享；回到 `BaseCanvas` 时清空；猫与敌人**各一份** |
| 13 | 本地化 | 由作者在编辑器配置 |
| 14 | EA 网格 | `GridLayoutGroup` + 外套 `ScrollRect`，行列间隔由作者在 Inspector 调 |
| 15 / L1 | 分帧绑定 | 首屏同步，屏外每帧 N 个（默认可调），滚动跳入未绑定区立即补齐 |
| A | 全组多选 | 是（组只约束 UI，不影响判定） |
| B | AND + Traits 多选 | 语义为「同时具备」 |
| E / M / N | 本能 | **取消「含本能」开关**。已解锁本能的角色，本能数据自动注入其 3 / 4 阶（沿用 `TalentData.CanApplyToForm`，`form index >= 2`） |
| F | 过滤粒度 | 角色级（命中则该角色所有已解锁阶照常显示，阶段仍由玩家自选） |
| I | `indexShowAll` | 独立；为 `true` 时 `unlocked?` 条件短路失效 |
| K / AG | 编辑期索引 | 做。`IPreprocessBuildWithReport` 构建前自动生成 + 手动菜单项 + Editor/Dev 下校验不符则警告并回退运行时扫描 |
| L / T / Z | 稀有度并入过滤器 | 并入。多选；与其它组之间为 AND，组内为 OR；**什么都不选 = 不过滤稀有度**；初始默认只选 0 |
| R | 命中数 + 条件标签条 | 做（其余创新项不做） |
| S | 敌人 `-pN` 形态 | 不做 |
| U | `rality` 语义劈分 | 降级为「当前展示角色的稀有度」。顶栏猫眼跟随当前展示角色；`LegendExchange_btn` 改为「当前展示角色稀有度 == 4」才显示 |
| V | 混排顺序 | 稀有度升序 → 编号升序，无分组标题 |
| W | 编队页默认 | 只展示稀有度 0，可接受 |
| X | 关卡稀有度限制 | 见[待确认事项](#10-待确认事项) |
| Y / AK | 稀有度 9 | 开发测试玩具单位，索引直接跳过；稀有度组只做 0~6 |
| AB | 头像 Sprite | 改为绑定时按需 `LoadSync` + LRU 缓存 |
| AD | 分步交付 | 接受：PR1 底座重构（行为零变化）→ PR2 过滤器功能 |
| AF | 索引未就绪时的面板 | 能力组置灰不可点，只允许选稀有度，索引就绪后解锁 |
| AH | 索引存 Cost | **不存**。`EquipCanvas` 的每阶 Cost 改为绑定时按需加载（只对可见行加载），同样避免全量 `LoadSync` |
| AI | 公开方法签名 | 同意修改（`ShowCertainCharacter` 增加 rarity 参数等） |
| AJ | 顶栏货币刷新 | 调用点从「切稀有度」移到「切展示角色」，并加「id 列表未变则跳过」短路 |

---

## 4. 过滤判定规格

### 4.1 判定伪代码

```text
# ── 候选阶段集 ──────────────────────────────
Tiers(char):
    猫:  { t ∈ [0,3] | 阶段存在(t) ∧ (已拥有 ? tire_unlocked[t] : true) }
         阶段存在(0) = data 资源存在
         阶段存在(t>0) = upgrade.cost[t-1].method != unavailable ∧ data 资源存在
         已拥有 = tire_unlocked[0]
    敌:  { 0 }   # 单一形态

# ── 单阶段标签 ──────────────────────────────
Tags(char, t) = 基础标签(char, t)
              ∪ (本能已解锁(char) ∧ t >= 2 ? 本能标签(char) : ∅)

# ── 角色命中 ────────────────────────────────
能力命中(char) =
    ∃ t ∈ Tiers(char):
        AND 模式 ? (∀ p ∈ 选中的非稀有度条件: p ∈ Tags(char, t))
        OR  模式 ? (∃ p ∈ 选中的非稀有度条件: p ∈ Tags(char, t))
    若「选中的非稀有度条件」为空 → 恒为 true（该组不参与过滤）

稀有度命中(char) =
    选中稀有度集合为空 ? true : char.rarity ∈ 选中稀有度集合

已获得命中(char) =
    (!unlockedOnly ∨ indexShowAll) ? true : 已拥有(char)

最终命中(char) = 稀有度命中 ∧ 能力命中 ∧ 已获得命中
```

### 4.2 关键语义说明

- **组不影响判定**：AND / OR 作用在「所有被选中的单项」上，组的边界只用于约束 UI（本次全组多选，所以组实际上只是视觉分区）。唯一例外是**稀有度组**：它组内恒为 OR（一个角色不可能有两个稀有度），且与其它条件之间恒为 AND。
- **逐阶严格判定**：`AND + Traits(Red, Blk)` 对「0 阶只克红、2 阶只克黑」的猫**不命中**。这是刻意的——不能让玩家以为某个形态能同时克两色。
- **本能注入**：取消了「含本能」开关。本能是角色级资源（`Units/Cat Units/{r}/{code}/talent`），只在 `form index >= 2` 生效（`TalentData.MinFormIndex = 2`），且只有存档里 `talent_unlocked == true` 才注入 → 既自然又不透视。
- **未获得角色**：`Tiers` 取「阶段存在」的全部 4 阶（因为没有 `tire_unlocked` 可依据），但本能必然未解锁 → 不注入本能标签。

### 4.3 nameCode 编码（与 `IndexViewer` 完全一致）

| 组 | nameCode | 图标路径 | 说明 |
| --- | --- | --- | --- |
| 精英 | `N:s` | `EAIcons/s` | `cd.isEliteUnit` |
| DRE | `N:dre:m` / `i` / `t` / `a` / `s` | `EAIcons/dre-*` | massiveDamage / insaneDamage / tough / aegis / strongAgainst |
| 针对职业 | `N:ac:1`~`N:ac:5` | `EAIcons/ac-*` | Warrior / Deffender / Magician / Supporter / Practician |
| 效果 | `N:e:{EffectName 数值}` | `EAIcons/e-*` | |
| 能力 | `N:a:{AbilityName 数值}` | `EAIcons/a-*` | |
| 攻击类型抗性 | `N:ra:{AttackType 数值}` | `EAIcons/ra-*` | |
| 效果抗性 | `N:re:{EffectName 数值}` | `EAIcons/re-*` | |
| Traits | `N:t:0`~`N:t:9` | `EAIcons/traits/t-*` | **新增**，`EAIconResolver` 需扩展 |
| SubTraits（猫） | `N:st:0`~`N:st:3` | `EAIcons/traits/st-*` | **新增** |
| SubTraits（敌） | `N:ste:0`~`N:ste:3` | `EAIcons/traits/st-e-*` | **新增** |
| Career | `N:c:1`~`N:c:5` | `EAIcons/traits/c-*` | **新增** |

> Traits / SubTraits / Career 三组在面板上**用预制体固定子物体**（与 `IndexViewer` 的 `TraitsList` / `SubTraitsList` / `CareerList` 同构，按 child index 对应）。扩展 `EAIconResolver` 的目的是让「已选条件标签条」（R）能按 code 取回图标。稀有度标签用文字（Normal / EX / …），无图标。

### 4.4 EA 列表的成员筛选

```text
候选 = 全部 EffectName / AbilityName / AttackType 枚举值 + DRE 5 项 + AgainstCareer 5 项 + 精英
排除 = 带 [EditorBrowsable(EditorBrowsableState.Never)] 的枚举值
     ∪ Inspector 上的额外排除列表（默认：a:500 a:999 a:100 a:101 a:102 a:103 e:0 a:0 ra:0）
排序 = 精英 → DRE → AgainstCareer → Effects → Abilities → 攻击类型抗性 → 效果抗性（与 IndexViewer 一致），组内按枚举数值升序
```

自动排除的实际效果（已核对资源目录）：`ra-4`(baseCannon)、`a-23`~`a-29`(buff_*) 会被排除，即使图标文件存在。

---

## 5. 索引资源数据结构

编辑期生成，运行时只读。

资源路径：`Resources/Data/UnitFilterIndex.asset`，运行时用 `Resources.Load` 取。选 Resources 而不走 Addressables 的理由：它是启动期就要用的小资源，不希望它的可用性依赖 `BundledAddressables.EnsureInitialized` 的时序。

```csharp
public class UnitFilterIndexAsset : ScriptableObject
{
    public int formatVersion;      // 结构变更时自增，运行时不匹配即回退运行时扫描
    public int sourceUnitCount;    // 生成时扫到的角色总数，用于 Editor/Dev 下的过期校验

    public CatEntry[] cats;
    public EnemyEntry[] enemies;

    [Serializable] public class TierTags
    {
        public int traitMask;      // bit0..bit9  = Red Flt Blk Mtl Ang Aln Z Re Aku None
        public int subMask;        // bit0..bit3  = Starred Colossus Behemoth Sage
        public int careerMask;     // bit0..bit4  = Warrior Deffender Magician Supporter Practician
        public string[] eaCodes;   // nameCode 列表，如 "N:a:14" "N:dre:m" "N:ac:3"
    }

    [Serializable] public class CatEntry
    {
        public int rarity;         // 0..6（9 跳过）
        public string code;        // "000" 三位
        public bool[] tierExists;  // 长度 4
        public TierTags[] tierTags;// 长度 4，不存在的阶段为空
        public bool talentExists;  // 做了 talent 资源
        public TierTags talentTags;// 本能自身的标签（运行时按 talent_unlocked && tier>=2 并集）
    }

    [Serializable] public class EnemyEntry
    {
        public string code;        // "e002"
        public int categoryId;     // 预留：未来 e / b / p 分类（当前恒 0）
        public TierTags tags;
    }
}
```

### 5.1 为什么把本能拆成独立一层

决策 M 要求「已解锁本能的角色，本能自动注入 3 / 4 阶」。本能是否解锁是**存档状态**，编辑期算不出来，所以索引只能存「本能自身的标签」，运行时再做并集：

```csharp
TierTags Effective(CatEntry e, int tier, bool talentUnlocked)
    => (talentUnlocked && e.talentExists && tier >= TalentData.MinFormIndex)
        ? Union(e.tierTags[tier], e.talentTags)
        : e.tierTags[tier];
```

本能解锁后（`CatIndexCanvas.OnTalentUnlockedFromBoard`）只需失效该角色一条缓存。

### 5.2 不存的字段

- **Cost / HP / Name**：决策 AH，不存。`EquipCanvas` 展示每阶 Cost 所需的 `data` 改为**绑定时按需加载**（只对可见行的已解锁阶段加载），配合分帧绑定后单帧最多几十次加载，远低于现在的上千次。
- **稀有度 9**：决策 Y / AK，生成时直接跳过。

---

## 6. 文件清单

### 6.1 新增

| 文件 | 阶段 | 职责 |
| --- | --- | --- |
| `Script/Editor/UnitFilterIndexBuilder.cs` | PR1 | 编辑期扫描资源生成索引；菜单项 + 构建前自动生成（`IPreprocessBuildWithReport`） |
| `Script/System/UnitFilterIndexAsset.cs` | PR1 | 索引 ScriptableObject 定义（§5） |
| `Script/System/UnitFilterIndex.cs` | PR1 | 运行时入口：加载索引 / 查询标签 / 校验与回退 / 本能并集 |
| `Script/System/UnitIconCache.cs` | PR1 | 头像 Sprite 按需 `LoadSync` + LRU |
| `Script/System/CharacterFilter.cs` | PR2 | `CharacterFilterCriteria` + 判定函数 + `FilterIconCatalog`（EA 列表与排除规则） |
| `Script/UI/CharacterFilterBoard.cs` | PR2 | 过滤面板（功能面板，仿 `TalentUnlockBoard`） |
| `Script/UI/CharacterFilterTagStrip.cs` | PR2 | 列表上方的「命中数 + 已选条件标签条」（R） |
| `Resources/UI/FunctionalPanels/CharacterFilterBoard.prefab` | PR2 | **由作者制作**，脚本预留 SerializeField |

### 6.2 修改

| 文件 | 阶段 | 改动 |
| --- | --- | --- |
| `Script/UI/VirtualizedScrollGrid.cs` | PR1 | 新增 `SetDataStaggered()` 分帧绑定 |
| `Script/UI/CatIndexCanvas.cs` | PR1 + PR2 | 最大头，详见 §7.4 / §8.3 |
| `Script/UI/EquipCanvas.cs` | PR1 + PR2 | 列表源改索引 + 按需加载；接入过滤 |
| `Script/UI/EnemyIndexCanvas.cs` | PR1 + PR2 | 同上 |
| `Script/UI/IndexCatButton.cs` | PR1 | 存下 rarity 并回传 |
| `Script/UI/IndexViewer.cs`（`EAIconResolver`） | PR2 | `NameCodeToPath` 扩展 `t` / `st` / `ste` / `c` 四种 kind |
| `Script/System/BaseCanvas.cs` | PR2 | `OnEnter` 清空静态过滤条件（决策 O(a)） |

---

## 7. PR1：列表底座重构（行为零变化）

> **验收标准：三个页面的可见行为与改动前完全一致**（稀有度仍单选、无过滤面板、`ToggleUnowned_btn` 仍在），只是数据源换成索引、图标按需加载、绑定分帧。这样出问题能立即定位到是底座还是过滤。

### 7.1 索引生成器

1. 扫描 `Bundled/Units/Cat Units/{0..6}/{code}/`：
   - `{tier}/data` 存在性 → `tierExists`（配合 `upgrade.cost[tier-1].method != unavailable`）
   - 读 `data` 提取 `TierTags`
   - 读 `talent` 提取 `talentTags` / `talentExists`
2. 扫描 `Bundled/Units/Enemy Units/{code}/` → `EnemyEntry`
3. 跳过稀有度 9
4. 输出 `UnitFilterIndexAsset`，写入 `formatVersion` 与 `sourceUnitCount`
5. 入口：
   - 菜单 `Tools/Rebuild Unit Filter Index`
   - `IPreprocessBuildWithReport.OnPreprocessBuild` 重新生成（保证正式包永不过期）

### 7.2 运行时索引

```csharp
public static class UnitFilterIndex
{
    public static bool IsReady { get; }
    public static IEnumerator EnsureBuilt();                  // 加载资源（极快）或回退运行时扫描（分帧）
    public static IReadOnlyList<CatEntry> Cats { get; }        // 按 rarity → code 升序（决策 V）
    public static IReadOnlyList<EnemyEntry> Enemies { get; }
    public static TierTags GetTierTags(int rarity, string code, int tier, bool talentUnlocked);
    public static void InvalidateTalent(int rarity, string code);  // 本能解锁后调
}
```

- Editor / Development Build 下校验 `sourceUnitCount` 与 `formatVersion`，不符则 `LogWarning` + 回退运行时扫描（决策 AG）。
- 正式包不做校验（构建前已自动生成）。

### 7.3 头像按需加载 + 分帧绑定

- `UnitIconCache.GetDeployIcon(rarity, code, tier)`：命中返回，否则 `LoadSync` 并进 LRU（容量可配，默认 256）。
- `VirtualizedScrollGrid.SetDataStaggered(data, perFrame)`：
  - 首屏可见行**同步**绑定（避免白屏）
  - 屏外 preload 行按 `perFrame` 逐帧绑定
  - 滚动跳入未绑定区间时立即同步补齐（避免空洞）
  - 新一轮 `SetData*` 要能打断上一轮未完成的分帧协程
- `EnemyIndexCanvas` 是主要受益者（4 列 × preload 10 行 ≈ 首帧 100+ 个）。

### 7.4 `CatIndexCanvas` 重构清单

**删除字段与方法**

| 对象 | 替代物 |
| --- | --- |
| `rarityCodesCache` / `rarityIconsCache` | `UnitFilterIndex.Cats` |
| `currentRarityIconCache` | `UnitIconCache` |
| `unlockedBaseTireCache` | `CharacterUpgradeSave.GetDetails` 直读（本身有缓存）或继续保留为轻量缓存 |
| `activeHeadIcons` / `pooledHeadIcons` / `lastVisibleStart` / `lastVisibleEnd` / `headIconViewport` | 早已被 `VirtualizedScrollGrid` 取代的残留手写虚拟化，连带 `RefreshVisibleHeadIcons` / `RecycleAllActiveHeadIcons` / `ResetVirtualizedIcons` / `RefreshVirtualizedContentSize` / `OnHeadIconScrolled` 一并清理 |
| `RebuildHeadIconsLegacy` | 只保留 `VirtualizedScrollGrid` 一条路径 |
| `EnsureRarityCacheBuilt` | `UnitFilterIndex.EnsureBuilt` |

**修改字段与签名**

```diff
- public int rality = 0;                     // 页面级稀有度
+ public int rality = 0;                     // 语义降级：当前展示角色的稀有度（决策 U）

- public void ShowCertainCharacter(string code)
+ public void ShowCertainCharacter(int rarity, string code)
```

- `IndexCatButton` 存下 `SetCharacterCode(rality, code)` 里的 rarity，`ShowCharacter()` 改调 `CIC.ShowCertainCharacter(rarity, character_code)`。
- `currentRarityCodes` 的元素从 `string code` 改为能带 rarity 的轻量结构（或直接存索引下标），为 PR2 的混排做好准备。
- `RefreshFrameUICurrenciesForRarity()`：调用点从 `LoadCharatersFromRalityRoutine` 移至 `ShowCertainCharacter`，并在 `runtimeExtraCurrencyIds` 未变时跳过 `FrameUI.SetCurrentExtraCurrencies`（决策 AJ）。
- `RefreshLegendExchangeButton()` / `CanLegendExchange()` 里的 `rality != LegendExchangeRarity` 判定自然变为「当前展示角色稀有度」语义，无需改代码，但**需重测**。

### 7.5 `EquipCanvas` / `EnemyIndexCanvas`

- `EquipCanvas.LoadCharatersFromRality`：循环 1000 次 `LoadSync` 改为遍历 `UnitFilterIndex.Cats`；`EquipListEntry` 不再预装 `TireIcons` / `TireCosts`，改为 `BindEquipHeadIcon` 里按需取（图标走 `UnitIconCache`，Cost 按需 `LoadSync(data)` 并缓存）。
- `EnemyIndexCanvas.LoadEnemies`：`Exists` 千次循环 → 遍历 `UnitFilterIndex.Enemies`；`EnemyListEntry.Icon` 改按需。
- 两页的 `SetData` 改为 `SetDataStaggered`。

---

## 8. PR2：过滤器功能

### 8.1 数据层 `CharacterFilter.cs`

```csharp
public enum FilterMode { And, Or }

public class CharacterFilterCriteria
{
    public FilterMode Mode = FilterMode.And;
    public readonly HashSet<int> Rarities = new HashSet<int>();     // 空 = 不过滤稀有度
    public readonly HashSet<int> Traits = new HashSet<int>();       // 0..9
    public readonly HashSet<int> SubTraits = new HashSet<int>();    // 0..3
    public readonly HashSet<int> Careers = new HashSet<int>();      // 0..4
    public readonly HashSet<string> EACodes = new HashSet<string>();// nameCode
    public bool UnlockedOnly = false;

    public bool HasAbilityCondition { get; }   // 非稀有度条件是否为空
    public bool IsEmpty { get; }               // 全组皆空（含稀有度）
    public CharacterFilterCriteria Clone();
    public bool ContentEquals(CharacterFilterCriteria other);
    public static CharacterFilterCriteria Default();               // 只选稀有度 0
}

public static class CharacterFilterEvaluator
{
    // 按 §4.1 伪代码实现
    public static bool MatchesCat(CharacterFilterCriteria c, UnitFilterIndexAsset.CatEntry e);
    public static bool MatchesEnemy(CharacterFilterCriteria c, UnitFilterIndexAsset.EnemyEntry e);
}

public static class FilterIconCatalog
{
    // EA 列表（§4.4）：枚举反射 + Never 排除 + 额外排除列表
    public static IReadOnlyList<string> EACodes { get; }
    public static void SetExtraExclusions(IEnumerable<string> codes);
}
```

静态共享（决策 J / O / AA）：

```csharp
public static class CharacterFilterSession
{
    public static CharacterFilterCriteria Cat   { get; }   // CatIndex + Equip 共用
    public static CharacterFilterCriteria Enemy { get; }   // EnemyIndex 专用
    public static void ResetAll();                         // BaseCanvas.OnEnter 调
}
```

### 8.2 面板 `CharacterFilterBoard.cs`

```csharp
public class Options
{
    public bool ShowRarityGroup;        // 敌人页当前为 false（预留未来 e/b/p 分类）
    public bool AllowUnlockedToggle;    // 编队页 false（强制开且禁用）
    public bool UseEnemySubTraitIcons;  // 敌人页用 st-e-*
    public Func<CharacterFilterCriteria, int> HitCounter;   // 实时命中数
    public int TotalCount;
}

public void Initialize(CharacterFilterCriteria current, Options opts,
                      Action<CharacterFilterCriteria> onConfirm);
public void Close();   // = Destroy(gameObject)
```

**SerializeField 预留**（prefab 由作者搭）：

| 字段 | 说明 |
| --- | --- |
| `RarityList` (Transform) | 固定 7 个子物体，按 child index = rarity |
| `TraitsList` / `SubTraitsList` / `CareerList` (Transform) | 固定子物体，与 `IndexViewer` 同构同序 |
| `EAGridRoot` (RectTransform + GridLayoutGroup) | 行列间隔、cellSize 由作者在 Inspector 调 |
| `EAScrollRect` | 外套滚动 |
| `EAButtonPrefab` | 单个图标按钮（`Image` + `Button`） |
| `UnlockedToggle` | |
| `AndOrButton` + `AndOrText` | |
| `ConfirmButton` / `CancelButton` / `ResetButton` | |
| `HitCountText` / `DisabledHintText` | 命中数与禁用原因 |
| `RaycastBlocker` | 全屏遮罩，拦住面板下的点击 |

**交互规则**

1. 打开时深拷一份 `criteria` 作为编辑副本；取消 = 丢弃副本。
2. 每次点击重算命中数并刷新「确定」可用性：
   - `IsEmpty`（全空）→ 禁用，提示「至少选择一个条件」
   - 命中 0 → 禁用，提示「没有符合条件的角色」
   - 其余情况可用；与上次完全相同时**静默 no-op**（点确定 = 直接关闭，不重建列表）
3. 「重置」= `CharacterFilterCriteria.Default()`（只选稀有度 0），**不是全清空**，避免「重置后确定被禁用」的死局。
4. 索引未就绪时（决策 AF）：Traits / SubTraits / Career / EA 四组置灰不可点，只开放稀有度组；命中数显示 `…`；`EnsureBuilt` 完成后解锁。
5. 面板打开时**不销毁**当前展示的角色模型（区别于 `ChangeBGPage`）。
6. 面板是独占的：已打开时再点过滤按钮直接 return（仿 `OnTalentClicked`）。

### 8.3 页面接入

**共同**

- 新增 `[SerializeField] Button Filter_btn` 与 `CharacterFilterTagStrip`。
- 点击 → `Instantiate(Resources.Load("UI/FunctionalPanels/CharacterFilterBoard"))` → `SetParent(transform, false)` → `Initialize(...)`。
- `onConfirm` → 写回 `CharacterFilterSession.Cat/Enemy` → 重建列表 → 刷新标签条 → 展示结果首项。

**`CatIndexCanvas`**

- 删 `ToggleUnowned_btn` / `ToggleUnowned_image` / `ToggleShowUnowned_sprite` / `ToggleHideUnowned_sprite` 四个字段，删 `ToggleUnownedCharacters()` / `RefreshUnownedToggleVisual()`，`showUnownedCharacters` 由 `criteria.UnlockedOnly` 取代。
- `RalityOption` 从页面移除（或保留作为快捷入口 —— 见[待确认事项](#10-待确认事项)）。
- 列表构建：遍历 `UnitFilterIndex.Cats` → `MatchesCat` → 按 rarity 升序、code 升序排列（决策 V）。
- 首次进页：`criteria` 为 `Default()`（只稀有度 0），与现在的默认表现一致。

**`EquipCanvas`**

- `Options.AllowUnlockedToggle = false`，Toggle 显示为「开且禁用」，且**不把 `UnlockedOnly` 写回共享 criteria**（否则回到图鉴页会变成只看已拥有）。
- 列表构建时额外叠加 `tire_unlocked[0]` 硬条件（现有行为）。

**`EnemyIndexCanvas`**

- `Options.ShowRarityGroup = false`、`UseEnemySubTraitIcons = true`。
- `indexShowAll == true` 时 `UnlockedOnly` 短路（决策 I）。

### 8.4 标签条 `CharacterFilterTagStrip`

- 左侧文字：`命中 N / M`。
- 右侧横向滚动的小图标列：每个已选条件一个（走扩展后的 `EAIconResolver`；稀有度用文字标签），点「×」单独移除并立即重建列表。
- 无条件时整条隐藏。

---

## 9. 风险与回归测试清单

### 9.1 高风险点

| 风险 | 说明 | 缓解 |
| --- | --- | --- |
| `CatIndexCanvas` 耦合过重 | 它同时管升级 / 进化 / 本能 / 传说票 / 熟练度 / 加载态守卫，`rality` 有 46 处引用 | PR1 行为零变化，先单独验证底座；`rality` 只降级语义不改名，减少 diff 面 |
| Inspector 绑定静默失效 | 改了公开方法签名（决策 AI）后，若 prefab 里有通过 Inspector OnClick 直接绑 `CatIndexCanvas` 方法的按钮，会**不报错地失效** | 已核对 `IndexCatButton` / `IndexCatInfoShow` / `IndexEnemyButton` 全部是代码 `AddListener`；**仍需作者在编辑器里逐个检查 `UpgradeCanvas.prefab` 的按钮 OnClick 列表** |
| `isLoadingRarityCharacters` 守卫吞调用 | `ShowCertainCharacter` / `ShowCertainCharInTire` 在加载态为 true 时直接 return。应用过滤会触发重建，期间的点击会被静默丢弃 | 过滤确认后先关面板再重建；重建期间禁用列表交互（沿用 `SetRarityLoadingState`）；重建结束后再展示结果首项 |
| 分帧绑定出现空洞 | 快速拖动滚动条跳到尚未绑定的区间 | `RefreshVisible` 里对未绑定索引立即同步补齐；新一轮 `SetDataStaggered` 必须打断上一轮协程 |
| 索引过期 | 编辑器里改了 `data` 忘了重生成 | 构建前自动生成 + 菜单手动 + Editor/Dev 下 `sourceUnitCount` / `formatVersion` 校验并回退运行时扫描 |
| 弱条件全量 | 只选 `Career(Warrior)` 这类弱条件仍可能命中上百只，T 的阀门防不住 | 真正防线是按需加载（AB）+ 分帧绑定（L1），二者为必做项 |
| LRU 抖动 | 多稀有度混排时快速长距离滚动，LRU 容量不足会反复 `LoadSync` 同一批图标 | 容量可配（默认 256）；滚动方向预取；必要时提高容量 |

### 9.2 回归测试清单（PR1，要求行为零变化）

- [ ] 猫图鉴：切 7 个稀有度，列表内容 / 顺序 / 锁图标与改动前逐一比对
- [ ] 猫图鉴：`ToggleUnowned_btn` 显示 / 隐藏未拥有，两种状态下列表正确
- [ ] 猫图鉴：点角色 → 四个阶段按钮可用性、升级 / 进化 / 本能 / 熟练度面板正常
- [ ] 猫图鉴：Uber Rare 页传说票按钮出现，其余稀有度不出现；二次确认与兑换后刷新正常
- [ ] 猫图鉴：顶栏猫眼货币随稀有度（PR1 仍是稀有度级）正确切换，无重复 Instantiate
- [ ] 猫图鉴：本能解锁后图鉴图标高亮与数值叠加正常（索引失效路径生效）
- [ ] 编队：切稀有度列表正确，每阶图标与 Cost 显示正确，未解锁阶不显示
- [ ] 编队：点击入队 / 切阶 / 移除 / 换队 / 队名、Fan Rare 进 guest 槽（10~12）
- [ ] 编队：带稀有度 / 单位限制的关卡进入后，限制面板与强制槽位行为不变
- [ ] 敌人图鉴：列表完整（e002 起），未遭遇敌人显示 `UnknownImage`，`indexShowAll` 开关有效
- [ ] 三页：滚动到底再到顶，无空洞、无重复、无错位
- [ ] 三页：`Equip ↔ CatIndex` 互跳、返回键回退、回 BaseCanvas 再进，无残留与报错
- [ ] 性能：切稀有度 / 进页的单帧耗时明显下降（Profiler 对比改动前）

### 9.3 回归测试清单（PR2）

- [ ] 判定正确性：`AND + Traits(Red, Blk)` 对「0 阶克红、2 阶克黑」的猫**不命中**；对「某一阶同时克红黑」的猫命中
- [ ] 判定正确性：`OR + Traits(Red, Blk) + Ability(wave)` 命中三者任一
- [ ] 本能：已解锁本能的角色，仅凭本能新增的能力能在 3 / 4 阶被检索到；未解锁的同角色检索不到
- [ ] 未拥有角色：取全部存在阶段参与判定，且不叠本能
- [ ] 稀有度：多选为 OR，与能力条件为 AND；全不选 = 不过滤稀有度
- [ ] 阀门：全空时确定禁用；命中 0 时确定禁用并有提示；与上次相同时点确定 = 静默关闭
- [ ] 重置 = 恢复默认（只选稀有度 0），重置后确定可用
- [ ] 取消 = 丢弃编辑，列表与标签条不变
- [ ] 索引未就绪：能力组置灰、只能选稀有度，就绪后自动解锁
- [ ] 跨页：`Equip ↔ CatIndex` 过滤条件互相继承；回 BaseCanvas 后清空
- [ ] 敌人页：过滤条件与猫页互不干扰（两份静态）；`st-e-*` 图标正确
- [ ] 编队页：unlocked Toggle 为「开且禁用」，关闭面板后不污染共享条件
- [ ] 标签条：条件增删即时反映，点「×」单独移除生效
- [ ] EA 列表：`ra-4`、`a-23`~`a-29` 等 Never 项不出现；`a-500` / `a-999` / `a-100`~`a-103` / `*:0` 不出现

---

## 10. 决策补充（已确认）

以下 5 条经评审确认，已并入正文执行。

| # | 事项 | 结论 | 理由 |
| --- | --- | --- | --- |
| 1 | 「重置」的语义 | ✅ **恢复默认**（只选稀有度 0、清空其它组） | 若为「全清空」，则重置后 `IsEmpty` 成立 → 确定被禁用 → 玩家只能点取消（而取消会把刚清掉的全还原），形成死局 |
| 2 | 「与上次相同」是否禁用确定 | ✅ **不禁用**，改为静默 no-op（点确定 = 直接关闭，不重建列表） | 禁用主操作按钮且无解释是反模式；玩家开面板什么都没改想关掉时，第一反应点的就是高亮的「确定」。性能目的用内部比对即可达到 |
| 3 | 「弱条件全量」的防线归属 | ✅ T 的阀门只防「零条件全量」，防不住「只选 Career(Warrior)」这类弱条件；真正防线是按需加载（AB）+ 分帧绑定（L1），二者列为**必做** | 避免把 T 当成性能保障而漏做 AB/L1 |
| 4 | 关卡稀有度限制联动（原问题 X） | ✅ **本次不做**，在 `ApplyRestrictionContext` 留 TODO 注释 | `RestrictionRules` 已有 `allowRarities` / `denyRarities`，联动收益明确，但属编队页独立议题，不拖慢本次交付 |
| 5 | 猫图鉴 / 编队页是否保留 `RalityOption` | ✅ **移除，不保留快捷入口**（稀有度统一进过滤面板） | 稀有度与能力条件统一到一处，避免两套过滤器交叉 |

### 10.1 需要作者在编辑器侧完成的事

| 事项 | 阶段 |
| --- | --- |
| 检查 `Resources/UI/Pages/UpgradeCanvas.prefab` 里有无通过 Inspector OnClick 直接绑 `CatIndexCanvas` 方法的按钮（签名变更会静默失效） | PR1 开工前 |
| 删除 `UpgradeCanvas.prefab` 上的 `ToggleUnowned` 按钮，新增「过滤器」按钮并挂到 `Filter_btn` | PR2 |
| 制作 `Resources/UI/FunctionalPanels/CharacterFilterBoard.prefab`，按 §8.2 的字段表挂引用；EA 网格的 `cellSize` / `spacing` 自行调整 | PR2 |
| 制作列表上方的标签条节点并挂 `CharacterFilterTagStrip` | PR2 |
| 配置 AND / OR、`unlocked?`、确定 / 取消 / 重置、禁用提示的本地化文案 | PR2 |
| 若保留 `RalityOption`（待确认 #5），需把它改造成多选条的美术 | PR2 |

---

## 11. 明确不在本次范围

| 项 | 原因 |
| --- | --- |
| 索引存 `Cost` / `HP` / `Name` | 决策 AH：过滤价值低。`EquipCanvas` 的 Cost 改为按需加载解决 |
| 排序（Cost / HP / 等级 / 解锁时间） | 决策 R：本次只做命中数 + 标签条 |
| 按名字搜索 | 同上 |
| 过滤条件预设收藏（3 槽） | 同上 |
| 编队页「按本关敌人自动生成过滤」 | 同上（但索引就绪后实现成本很低，可作为后续独立需求） |
| 「不命中变灰但仍显示」模式 | 同上 |
| 敌人 `-pN` 变身形态参与过滤 | 决策 S：收益低，且当前 `Bundled/Units/Enemy Units` 下无任何 `-pN` 资源 |
| 稀有度 9 | 决策 Y：开发测试玩具单位，不进游戏 |
| 「含本能」开关 | 决策 M：改为已解锁本能自动注入 3 / 4 阶，无需开关 |
| 三态 `unlocked?`（已解锁 / 未解锁 / 不限） | 决策 G：只做两态（开 = 只看已获得，关 = 不限） |
| 「组内 OR、组间 AND」的 SMART 模式 | 决策 B：AND 语义确认为「同时具备」，不引入第三种模式 |

---

## 12. 交付顺序

```text
PR1  索引生成器 → 运行时索引 → UnitIconCache → SetDataStaggered
     → CatIndexCanvas 底座重构 → EquipCanvas → EnemyIndexCanvas
     → 回归测试 §9.2（要求行为零变化）

PR2  CharacterFilter.cs → EAIconResolver 扩展 → CharacterFilterBoard
     → CharacterFilterTagStrip → 三页接入 → 删 ToggleUnowned
     → BaseCanvas 清空钩子 → 回归测试 §9.3
```

---

## 13. PR1 实施记录

> 本章在 PR1 落地后补写，记录**实际做法与第 7 章计划的偏离**，以及实施过程中发现的新问题。
> 计划章节保持原样不改，便于回看当初的判断。

### 13.1 提交清单

| Phase | 提交 | 内容 |
| --- | --- | --- |
| 1a | `38edccc6` | `UnitFilterIndexAsset` + `UnitTagExtractor` |
| 1b | `49654826` | `UnitFilterIndexBuilder`（菜单 + 构建前钩子） |
| 1c | `ca04de72` | `UnitFilterIndex` 运行时入口 + 过期回退；抽出 `UnitAssetScan` |
| 1d | `8a261dbc` | `UnitIconCache` 按需加载 |
| 1e | `79c35e0d` | `VirtualizedScrollGrid.SetDataStaggered` |
| 1f | `1e0fa04f` | `CatIndexCanvas` 换源 + 删 195 行死代码 |
| 1g | `b60590fe` | `EquipCanvas` 换源 + 每阶图/耗费按需读 |
| 1h | `7e309225` | `EnemyIndexCanvas` 换源 |
| 1i | `dbfe80c0` | `CharacterUpgradeSave.EnumerateAllIds` 走索引 |
| 1j | `637cf959` | 页面返回状态修复（见 §13.4） |

### 13.2 与计划的偏离

**① 取消 LRU（原决策 AB 作废）。**
计划里给 `UnitIconCache` 设计了 LRU 淘汰，实施时发现这是自我欺骗：

- `BundledAddressables.LoadSync` 已按地址永久缓存 handle（`BundledAddressables.cs:63`/`:82`），
  `handleCache` 只有读写、没有 `Remove` 也没有 `Clear`。上层淘汰自己的字典，下层 handle 照旧持有。
- Addressables 的 Units 组是 `m_BundleMode: 0`（PackTogether），9244 个条目打进同一个 bundle。
  战斗中必然引用这个 bundle，所以即使真的释放了单个 Sprite，bundle 也不会卸载，内存基本不回收。

按需加载本身仍然有价值（消掉进页时的单帧突发、没浏览过的单位不占内存），但淘汰逻辑是纯粹的复杂度。
要真正解决内存，得先把 Units 组拆包——那是独立的一件事，见 §13.5。

**② 新增 `UnitAssetScan`（计划里没有这个文件）。**
「什么算一个存在的单位 / 存在的阶」这组判据，生成器和运行时新鲜度校验都要用。
如果各写一份，两边迟早分叉，结果是新鲜度校验天天误报，然后被所有人无视——
那它就等于不存在。所以抽成唯一实现。

放在**运行时程序集**并用 `#if UNITY_EDITOR` 包住，而不是放 Editor 程序集：
依赖方向只能 Editor → Runtime，运行时的新鲜度校验没法引用 Editor 程序集里的类型。

**③ 新鲜度校验只在编辑器做。**
只有编辑器能便宜地数出「当前到底有多少个单位」（`AssetDatabase`）。
其它环境靠构建前钩子保证索引是新的，运行时不再重复验证。

**④ 索引「存在」判据取最严格的一组（用户裁决）。**

- 角色存在：`0/data` ∧ `0/icon_deploy` 都在。
- 阶存在：该阶 `data` ∧ `icon_deploy` 都在 ∧（`tier > 0` 时 `upgrade.cost[tier-1].method != unavailable`）。

实扫结果：猫 **245** 个（0:9 / 1:39 / 2:34 / 3:27 / 4:115 / 5:13 / 6:8），敌 **202** 个，
`sourceUnitCount = 447`。

两处可见差异，都已确认可接受：

- 敌人 `e022` 从列表消失（有 `enemy_icon` 无 `data`）。它本来就点不开——
  `ShowCertainCharacter` 里 `LoadCharacterData` 返回 null，只打一条警告就 return。
  消失比留一个点了没反应的格子好。
- `EquipCanvas` 判断某阶是否可用，从「icon 和 data 读得到」变成索引的 `tierExists`，
  多了 `method != unavailable` 一条。要三个条件同时成立才有差别（资源齐全 + 存档已解锁 + 标了 unavailable），
  正常数据凑不出来；用户确认 unavailable 的阶玩家本来也拿不到。
  好处是编队页和图鉴页口径一致了（图鉴页本来就隐藏 unavailable 的阶）。

**⑤ 资源存在性用通配匹配，不写死扩展名。**
工程里 `icon_deploy` 有 705 个 `.png` 和 29 个 `.PNG`，而 `AssetDatabase` 的路径是大小写敏感的。

**⑥ 目录名过滤。**
猫只认三位纯数字（忽略 `1/rrh`、`4/*locked`、`4/1220`），敌只认 `e` + 三位数字
（忽略 `b100`、`c000~c009`、`f059`、`noca`、`e101xxx`）。

### 13.3 清掉的死代码

引入 `VirtualizedScrollGrid` 时，`CatIndexCanvas` 里留下了一整套旧的虚拟化实现没删，
两套同名逻辑并存（共 195 行）。这次一并清掉：

`RefreshVisibleHeadIcons` / `BindHeadIcon` / `GetOrCreateHeadIcon` / `RecycleHeadIcon` /
`RecycleAllActiveHeadIcons` / `DestroyAllHeadIconPoolObjects` / `ResetVirtualizedIcons` /
`RefreshVirtualizedContentSize` / `OnHeadIconScrolled` / `RebuildHeadIconsLegacy`，
以及字段 `activeHeadIcons` / `pooledHeadIcons` / `lastVisibleStart` / `lastVisibleEnd` / `headIconViewport`。

其中三处说明它们确实已经死了：

- `headIconViewport` 从未被赋值，恒为 null。
- `OnHeadIconScrolled` 没有注册到任何事件上。
- `RebuildHeadIconsLegacy` 的唯一调用点在 `virtualListReady == false` 的分支里，
  而它开头的空检查和 `virtualListReady` 的判断条件是同一组，所以必然立刻返回。

还删掉了 `unlockedBaseTireCache`。它是为了避让「`GetDetails` 每次都读盘」建的旁路缓存，
Phase 0b 给存档层加了内存缓存之后就没必要了；而且它需要在解锁时手动同步，漏一处就显示错误的锁图标。

### 13.4 实施中发现的既有 bug（Phase 1j 一并修了）

根因都在 `FrameUIDisplayer.ReturnToPrevious`：它把上一页的实例直接 `SetActive(true)` 复活，
`Start` 不会重跑。所以页面自己必须负责「返回时重新对齐状态」，而三个页面原本都没做。

1. **编队页返回后列表不刷新。**「编队 → 图鉴里进化/解锁 → 返回编队」看不到新角色或新阶，
   必须手动切一次稀有度。现在 `OnEnter` 区分首次打开和返回，返回时先算一个
   「谁解锁了哪几阶」的指纹跟上次比，变了才重建列表，没变只重绑可见项。
   不无条件重建是为了不丢滚动位置——玩家是从某个角色点进图鉴的，回来应该还在那里。
2. **图鉴页在自己之上打开编队页时两只猫叠在一起。** 立绘 `Instantiate` 到场景根，
   不跟着 Canvas 隐藏。`EquipCanvas.OnExit` 一直都销毁它，`CatIndexCanvas.OnExit` 却不管。
   现在两边口径统一：`OnExit` 销毁，返回时重建。
3. **图鉴里关掉背景选择页后立绘消失。** `CatIndexCanvas.ShowChangeBGPage` 为了避让会销毁立绘，
   但 `ChangeBGPage.OnDestroy` 里 `cic` 的分支是空转的（`ec` 和 `eic` 两个分支都有善后）。
   补上 `cic.RefreshDisplayCharacter()`。

另外两处加固：

- **协程被打断后页面彻底卡死。** Unity 在 `SetActive(false)` 时会杀掉协程，
  而 `isLoadingRarityCharacters` 是 `LoadCharatersFromRality` / `ShowCertainCharacter` /
  `ShowCertainCharInTire` 三者的总闸。玩家在列表还在铺的时候点进子页面，
  这个标志就永远停在 true，返回后整页点不动。
  分帧绑定把这个窗口从一帧放大到几十帧，所以必须处理：返回时发现标志还举着就复位并重跑加载。
- **`EquipCanvas.ShowCertainCharacter` 不检查 `CharacterData` 为 null**，直接读 `CD.UNITYAnimated`。
  存档里的队伍引用了已被重命名或删除的角色时会当场崩，而编队页崩了等于进不了关。改成报警告后返回。

### 13.5 待排期（本次范围外）

- **Units 组拆包。** 9244 个条目打进一个 bundle，影响首次加载时长和热更新粒度，
  也是 §13.2① 里 LRU 无意义的根本原因。
- **`IndexEnemyButton` 要么接上要么删掉。** `Enemy_HeadIcon` 预制体上挂着它，
  但 `EIC` 字段从来没被赋值，所以它注册的点击回调是空转的；
  真正起作用的是 `EnemyIndexCanvas.BindEnemyHeadIcon` 里 `AddListener` 的闭包。
- **`4/1220` 目录疑似误重命名。** `4/220/0` 的 Spine 资源（`Z52.*`）跑到了 `4/1220/0`，
  导致 `4/220` 这只猫的 0 阶没有动画资源。
- **`Script/GameMain/StrategyConfig.cs.meta` 和 `StrategyState.cs.meta` 未入库**，需要补一次提交。
