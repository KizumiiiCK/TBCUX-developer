using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public sealed class VirtualizedScrollGrid<TData>
{
    public sealed class Settings
    {
        public RectTransform Content;
        public ScrollRect ScrollRect;
        public GameObject ItemPrefab;
        public int Columns = 1;
        public float CellWidth = 200f;
        public float CellHeight = 200f;
        public int PreloadRows = 2;
        public bool DisableAutoLayout = true;
    }

    private readonly Settings settings;
    private readonly Action<GameObject, int, TData> bindItem;
    private readonly List<TData> items = new List<TData>();
    private readonly Dictionary<int, GameObject> activeItems = new Dictionary<int, GameObject>();
    private readonly Stack<GameObject> pooledItems = new Stack<GameObject>();

    private RectTransform viewport;
    private int lastStartIndex = -1;
    private int lastEndIndex = -1;
    private bool initialized;

    /// <summary>
    /// 每次换数据自增。分帧绑定的协程靠它判断自己是否已经被下一轮取代——
    /// 不然快速连点稀有度时，上一轮的协程会继续往新数据上绑旧索引。
    /// </summary>
    private int dataGeneration;

    public VirtualizedScrollGrid(Settings settings, Action<GameObject, int, TData> bindItem)
    {
        this.settings = settings;
        this.bindItem = bindItem;
    }

    public void Initialize()
    {
        if (initialized) return;
        if (settings.Content == null || settings.ScrollRect == null || settings.ItemPrefab == null) return;

        // Ensure ScrollRect drives the same content used by this virtualized grid.
        if (settings.ScrollRect.content != settings.Content)
        {
            settings.ScrollRect.content = settings.Content;
        }

        viewport = settings.ScrollRect.viewport != null
            ? settings.ScrollRect.viewport
            : settings.ScrollRect.GetComponent<RectTransform>();

        if (settings.DisableAutoLayout)
        {
            var grid = settings.Content.GetComponent<GridLayoutGroup>();
            if (grid != null) grid.enabled = false;
            var vertical = settings.Content.GetComponent<VerticalLayoutGroup>();
            if (vertical != null) vertical.enabled = false;
            var horizontal = settings.Content.GetComponent<HorizontalLayoutGroup>();
            if (horizontal != null) horizontal.enabled = false;
            var fitter = settings.Content.GetComponent<ContentSizeFitter>();
            if (fitter != null) fitter.enabled = false;
        }

        settings.Content.anchorMin = new Vector2(0.5f, 1f);
        settings.Content.anchorMax = new Vector2(0.5f, 1f);
        settings.Content.pivot = new Vector2(0.5f, 1f);

        settings.ScrollRect.onValueChanged.AddListener(OnScrollChanged);
        initialized = true;
    }

    public void SetData(IList<TData> data, bool resetScrollPosition = true)
    {
        if (!initialized) Initialize();
        if (!initialized) return;

        ReplaceItems(data, resetScrollPosition);
        RefreshVisible(true);
    }

    /// <summary>
    /// 分帧版的 <see cref="SetData"/>。首屏可见行同步绑定（不然会白屏一帧），
    /// 屏幕外的预载行按 <paramref name="perFrame"/> 逐帧补。
    ///
    /// <para>
    /// 调用方要用 StartCoroutine 跑它。敌人图鉴是主要受益者：4 列 × 预载 10 行，
    /// 一次 SetData 要在单帧里绑 100 多个条目。
    /// </para>
    ///
    /// <para>
    /// 分帧期间如果玩家滚到了还没绑定的区间，滚动回调走的是正常的 RefreshVisible，
    /// 会立刻把那一屏同步补齐，不会出现空洞——代价只是那一帧多绑几个。
    /// </para>
    /// </summary>
    public IEnumerator SetDataStaggered(IList<TData> data, int perFrame = 8, bool resetScrollPosition = true)
    {
        if (!initialized) Initialize();
        if (!initialized) yield break;

        ReplaceItems(data, resetScrollPosition);
        int generation = dataGeneration;

        // 首屏：只绑真正可见的行，预载行留给后面的帧。
        RefreshRange(true, 0, int.MaxValue, out _);

        int budget = Mathf.Max(1, perFrame);
        while (true)
        {
            yield return null;
            // 这一帧里可能已经换过数据（玩家连点了稀有度），那这一轮就该整个作废。
            if (generation != dataGeneration) yield break;

            RefreshRange(true, settings.PreloadRows, budget, out int pending);
            if (pending <= 0) break;
        }
    }

    private void ReplaceItems(IList<TData> data, bool resetScrollPosition)
    {
        dataGeneration++;

        items.Clear();
        if (data != null)
        {
            for (int i = 0; i < data.Count; i++) items.Add(data[i]);
        }

        lastStartIndex = -1;
        lastEndIndex = -1;
        RecycleAllActive();
        RefreshContentSize();

        if (resetScrollPosition)
        {
            settings.Content.anchoredPosition = new Vector2(settings.Content.anchoredPosition.x, 0f);
            Vector2 np = settings.ScrollRect.normalizedPosition;
            settings.ScrollRect.normalizedPosition = new Vector2(np.x, 1f);
        }
    }

    public void RefreshVisible(bool forceRefresh = false)
    {
        RefreshRange(forceRefresh, settings.PreloadRows, int.MaxValue, out _);
    }

    /// <summary>
    /// 刷新一次可见区间。
    /// </summary>
    /// <param name="preloadRows">本次用多少预载行。分帧绑定的首屏传 0。</param>
    /// <param name="bindBudget">本次最多新绑几个条目。<see cref="int.MaxValue"/> 表示不限。</param>
    /// <param name="pending">区间内还有多少个条目因为预算用完而没绑上。</param>
    private void RefreshRange(bool forceRefresh, int preloadRows, int bindBudget, out int pending)
    {
        pending = 0;
        if (!initialized) return;
        if (items.Count == 0)
        {
            RecycleAllActive();
            lastStartIndex = -1;
            lastEndIndex = -1;
            return;
        }

        int columns = Mathf.Max(1, settings.Columns);
        float cellHeight = Mathf.Max(1f, settings.CellHeight);
        float viewportHeight = viewport != null ? viewport.rect.height : 0f;
        float viewHeight = Mathf.Max(viewportHeight, cellHeight);
        int rows = Mathf.CeilToInt(items.Count / (float)columns);
        float totalHeight = rows * cellHeight;
        float normalized = settings.ScrollRect != null ? settings.ScrollRect.verticalNormalizedPosition : 1f;
        if (float.IsNaN(normalized) || float.IsInfinity(normalized)) normalized = 1f;
        float scrollRatio = 1f - Mathf.Clamp01(normalized); // 1 at top, 0 at bottom
        float scrollY = scrollRatio * Mathf.Max(0f, totalHeight - viewHeight);

        int preload = Mathf.Max(0, preloadRows);
        int startRow = Mathf.FloorToInt(scrollY / cellHeight) - preload;
        startRow = Mathf.Max(0, startRow);
        int visibleRows = Mathf.CeilToInt(viewHeight / cellHeight) + preload * 2 + 1;

        int startIndex = startRow * columns;
        int endIndex = Mathf.Min(items.Count - 1, (startRow + visibleRows) * columns - 1);

        if (!forceRefresh && startIndex == lastStartIndex && endIndex == lastEndIndex) return;

        var recycle = new List<int>();
        foreach (var pair in activeItems)
        {
            if (pair.Key < startIndex || pair.Key > endIndex) recycle.Add(pair.Key);
        }
        for (int i = 0; i < recycle.Count; i++)
        {
            int index = recycle[i];
            if (!activeItems.TryGetValue(index, out var go)) continue;
            activeItems.Remove(index);
            RecycleItem(go);
        }

        int budget = bindBudget;
        for (int i = startIndex; i <= endIndex; i++)
        {
            if (i < 0 || i >= items.Count) continue;
            if (activeItems.ContainsKey(i)) continue;
            if (budget <= 0)
            {
                pending++;
                continue;
            }

            var go = GetOrCreateItem();
            PositionItem(go, i);
            bindItem?.Invoke(go, i, items[i]);
            activeItems[i] = go;
            budget--;
        }

        if (pending == 0)
        {
            lastStartIndex = startIndex;
            lastEndIndex = endIndex;
        }
        else
        {
            // 区间没铺满就不能记下来，否则下一次 RefreshVisible 会因为「区间没变」提前返回，
            // 把没绑上的那些条目永远留成空洞。
            lastStartIndex = -1;
            lastEndIndex = -1;
        }
    }

    public void RebindVisible()
    {
        if (!initialized) return;
        foreach (var pair in activeItems)
        {
            int idx = pair.Key;
            if (idx < 0 || idx >= items.Count) continue;
            bindItem?.Invoke(pair.Value, idx, items[idx]);
        }
    }

    public void Dispose()
    {
        // 让还在跑的分帧协程下一帧自己退出。
        dataGeneration++;

        if (initialized && settings.ScrollRect != null)
        {
            settings.ScrollRect.onValueChanged.RemoveListener(OnScrollChanged);
        }
        initialized = false;

        foreach (var pair in activeItems)
        {
            if (pair.Value != null) UnityEngine.Object.Destroy(pair.Value);
        }
        activeItems.Clear();

        while (pooledItems.Count > 0)
        {
            var go = pooledItems.Pop();
            if (go != null) UnityEngine.Object.Destroy(go);
        }
    }

    private void OnScrollChanged(Vector2 _)
    {
        RefreshVisible(false);
    }

    private void RefreshContentSize()
    {
        int columns = Mathf.Max(1, settings.Columns);
        int rows = Mathf.CeilToInt(items.Count / (float)columns);
        float height = Mathf.Max(settings.CellHeight, rows * Mathf.Max(1f, settings.CellHeight));
        if (viewport != null) height = Mathf.Max(height, viewport.rect.height);

        Vector2 size = settings.Content.sizeDelta;
        float width = size.x;
        if (width < 1f && viewport != null) width = viewport.rect.width;
        settings.Content.sizeDelta = new Vector2(width, height);
    }

    private GameObject GetOrCreateItem()
    {
        if (pooledItems.Count > 0)
        {
            var go = pooledItems.Pop();
            go.SetActive(true);
            return go;
        }

        var created = UnityEngine.Object.Instantiate(settings.ItemPrefab, settings.Content);
        created.transform.localScale = GetPrefabScale();
        return created;
    }

    private void RecycleItem(GameObject go)
    {
        if (go == null) return;
        go.SetActive(false);
        pooledItems.Push(go);
    }

    private void RecycleAllActive()
    {
        foreach (var pair in activeItems)
        {
            RecycleItem(pair.Value);
        }
        activeItems.Clear();
    }

    private void PositionItem(GameObject item, int index)
    {
        var rt = item.GetComponent<RectTransform>();
        if (rt == null) return;

        int columns = Mathf.Max(1, settings.Columns);
        int row = index / columns;
        int col = index % columns;

        float x = (col - (columns - 1) * 0.5f) * settings.CellWidth;
        float y = -(row * settings.CellHeight + settings.CellHeight * 0.5f);

        rt.SetParent(settings.Content, false);
        rt.localScale = GetPrefabScale();
        rt.anchorMin = new Vector2(0.5f, 1f);
        rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(x, y);
    }

    private Vector3 GetPrefabScale()
    {
        if (settings.ItemPrefab == null) return Vector3.one;
        Vector3 scale = settings.ItemPrefab.transform.localScale;
        if (scale.x == 0f || scale.y == 0f || scale.z == 0f) return Vector3.one;
        return scale;
    }
}
