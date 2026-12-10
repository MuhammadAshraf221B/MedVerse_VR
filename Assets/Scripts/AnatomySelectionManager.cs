using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using TMPro;

public class AnatomySelectionManager : MonoBehaviour
{
    [Serializable]
    public class PartMetadata
    {
        public string source;
        public string objectName;
        public string shortName;
        public string fullName;
        public string regionGroup;
        public string subgroupOrGyrus;
        public string side;
        public string conceptId;
    }

    private enum SurroundingsMode
    {
        Normal,
        Transparent,
        Isolate
    }

    private struct SearchMatch
    {
        public MeshRenderer renderer;
        public string displayName;
        public string shortName;
        public int priority;
    }

    public event Action<string, PartMetadata> OnPartSelectionChanged;

    public string CurrentSelectedDisplayName { get; private set; } = "";
    public PartMetadata CurrentSelectedMetadata { get; private set; }
    public bool IsPartSelectMode => isPartSelectMode;

    [Header("Metadata CSV")]
    [SerializeField] private TextAsset metadataCsv;

    [Header("Mode & Part Name UI")]
    [SerializeField] private TextMeshProUGUI selectedPartText;
    [SerializeField] private Button toggleModeButton;
    [SerializeField] private TextMeshProUGUI modeButtonText;

    [Header("Visualization Mode Buttons")]
    [SerializeField] private Button highlightToggleButton;
    [SerializeField] private Button transparentToggleButton;
    [SerializeField] private Button isolateToggleButton;
    [SerializeField] private Color activeButtonColor = new Color(0.1f, 0.65f, 0.85f, 1f);
    [SerializeField] private Color inactiveButtonColor = new Color(0.18f, 0.21f, 0.26f, 0.95f);

    [Header("Search Bar UI")]
    [SerializeField] private TMP_InputField searchInputField;
    [SerializeField] private RectTransform searchResultsContainer;
    [SerializeField] private int maxSearchResults = 6;

    [Header("Highlight & Transparency Settings")]
    [SerializeField] private Color highlightColor = new Color(0.1f, 0.85f, 1f, 1f);
    [Range(0.03f, 0.5f)]
    [SerializeField] private float surroundingAlpha = 0.12f;

    private bool isPartSelectMode = false;
    private bool isHighlightEnabled = true;
    private SurroundingsMode surroundingsMode = SurroundingsMode.Normal;

    private BoxCollider wholeModelCollider;
    private XRGrabInteractable wholeModelGrab;

    private readonly List<MeshRenderer> allPartRenderers = new List<MeshRenderer>();
    private readonly Dictionary<MeshRenderer, Collider> partColliderMap = new Dictionary<MeshRenderer, Collider>();
    private readonly Dictionary<MeshRenderer, XRSimpleInteractable> partInteractableMap = new Dictionary<MeshRenderer, XRSimpleInteractable>();
    private readonly Dictionary<MeshRenderer, Material[]> originalMaterials = new Dictionary<MeshRenderer, Material[]>();
    private readonly Dictionary<Material, Material> ghostMaterialCache = new Dictionary<Material, Material>();
    private readonly Dictionary<string, PartMetadata> metadataLookup = new Dictionary<string, PartMetadata>(StringComparer.OrdinalIgnoreCase);

    private MeshRenderer currentSelectedRenderer;
    private Material highlightMaterial;

    void Awake()
    {
        wholeModelCollider = GetComponent<BoxCollider>();
        wholeModelGrab = GetComponent<XRGrabInteractable>();

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        highlightMaterial = new Material(shader);
        highlightMaterial.color = highlightColor;

        LoadMetadataFromCsv();
        SetupParts();
        SetupSearchUI();
        SetupButtons();
    }

    void Start()
    {
        UpdateVisualizationButtonsUI();
        ApplyModeState();
    }

    void Update()
    {
        if (IsTypingInAnyInputField())
            return;

        if (Keyboard.current != null && Keyboard.current.mKey.wasPressedThisFrame)
        {
            ToggleSelectionMode();
        }
    }

    private bool IsTypingInAnyInputField()
    {
        if (searchInputField != null && searchInputField.isFocused)
            return true;

        if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null)
        {
            TMP_InputField focusedInput = EventSystem.current.currentSelectedGameObject.GetComponent<TMP_InputField>();
            if (focusedInput != null && focusedInput.isFocused)
                return true;
        }

        return false;
    }

    void OnDestroy()
    {
        if (highlightMaterial != null) Destroy(highlightMaterial);
        foreach (var kvp in ghostMaterialCache)
        {
            if (kvp.Value != null) Destroy(kvp.Value);
        }
        ghostMaterialCache.Clear();
    }

    private void SetupButtons()
    {
        if (toggleModeButton != null)
            toggleModeButton.onClick.AddListener(ToggleSelectionMode);

        if (highlightToggleButton != null)
            highlightToggleButton.onClick.AddListener(ToggleHighlightOption);

        if (transparentToggleButton != null)
            transparentToggleButton.onClick.AddListener(ToggleTransparentOption);

        if (isolateToggleButton != null)
            isolateToggleButton.onClick.AddListener(ToggleIsolateOption);
    }

    public void ToggleHighlightOption()
    {
        isHighlightEnabled = !isHighlightEnabled;
        UpdateVisualizationButtonsUI();
        ApplyVisualizationState();
    }

    public void ToggleTransparentOption()
    {
        surroundingsMode = (surroundingsMode == SurroundingsMode.Transparent)
            ? SurroundingsMode.Normal
            : SurroundingsMode.Transparent;

        UpdateVisualizationButtonsUI();
        ApplyVisualizationState();
    }

    public void ToggleIsolateOption()
    {
        surroundingsMode = (surroundingsMode == SurroundingsMode.Isolate)
            ? SurroundingsMode.Normal
            : SurroundingsMode.Isolate;

        UpdateVisualizationButtonsUI();
        ApplyVisualizationState();
    }

    private void UpdateVisualizationButtonsUI()
    {
        SetButtonVisualState(highlightToggleButton, isHighlightEnabled);
        SetButtonVisualState(transparentToggleButton, surroundingsMode == SurroundingsMode.Transparent);
        SetButtonVisualState(isolateToggleButton, surroundingsMode == SurroundingsMode.Isolate);
    }

    private void SetButtonVisualState(Button btn, bool isActive)
    {
        if (btn == null) return;
        Image img = btn.GetComponent<Image>();
        if (img != null)
            img.color = isActive ? activeButtonColor : inactiveButtonColor;
    }

    private void LoadMetadataFromCsv()
    {
        metadataLookup.Clear();

        if (metadataCsv == null)
            metadataCsv = Resources.Load<TextAsset>("vr_parts_metadata");

        if (metadataCsv == null) return;

        string[] lines = metadataCsv.text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2) return;

        List<string> headers = ParseCsvLine(lines[0]);
        int idxObjectName = headers.IndexOf("object_name");
        int idxFullName = headers.IndexOf("full_name");
        int idxShortName = headers.IndexOf("short_name");
        int idxSource = headers.IndexOf("source");
        int idxRegion = headers.IndexOf("region_group");
        int idxSubgroup = headers.IndexOf("subgroup_or_gyrus");
        int idxSide = headers.IndexOf("side");
        int idxConcept = headers.IndexOf("concept_id");

        if (idxObjectName < 0 || idxFullName < 0) return;

        for (int i = 1; i < lines.Length; i++)
        {
            List<string> cols = ParseCsvLine(lines[i]);
            if (cols.Count <= Math.Max(idxObjectName, idxFullName)) continue;

            string objName = cols[idxObjectName];
            if (string.IsNullOrEmpty(objName)) continue;

            metadataLookup[objName] = new PartMetadata
            {
                objectName = objName,
                fullName = cols[idxFullName],
                shortName = idxShortName >= 0 && cols.Count > idxShortName ? cols[idxShortName] : "",
                source = idxSource >= 0 && cols.Count > idxSource ? cols[idxSource] : "",
                regionGroup = idxRegion >= 0 && cols.Count > idxRegion ? cols[idxRegion] : "",
                subgroupOrGyrus = idxSubgroup >= 0 && cols.Count > idxSubgroup ? cols[idxSubgroup] : "",
                side = idxSide >= 0 && cols.Count > idxSide ? cols[idxSide] : "",
                conceptId = idxConcept >= 0 && cols.Count > idxConcept ? cols[idxConcept] : ""
            };
        }
    }

    private List<string> ParseCsvLine(string line)
    {
        List<string> fields = new List<string>();
        bool inQuotes = false;
        StringBuilder current = new StringBuilder();

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                fields.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString().Trim());
        return fields;
    }

    private void SetupParts()
    {
        allPartRenderers.Clear();
        partColliderMap.Clear();
        partInteractableMap.Clear();

        MeshRenderer[] renderers = GetComponentsInChildren<MeshRenderer>(true);

        foreach (MeshRenderer mr in renderers)
        {
            if (mr.gameObject == gameObject) continue;

            allPartRenderers.Add(mr);
            originalMaterials[mr] = mr.sharedMaterials;

            Collider col = mr.GetComponent<Collider>();
            if (col == null)
                col = mr.gameObject.AddComponent<MeshCollider>();
            partColliderMap[mr] = col;

            XRSimpleInteractable interactable = mr.GetComponent<XRSimpleInteractable>();
            if (interactable == null)
                interactable = mr.gameObject.AddComponent<XRSimpleInteractable>();

            MeshRenderer capturedRenderer = mr;
            interactable.selectEntered.AddListener((SelectEnterEventArgs args) => OnPartSelected(capturedRenderer));
            partInteractableMap[mr] = interactable;
        }
    }

    private void SetupSearchUI()
    {
        if (searchInputField != null)
        {
            searchInputField.onValueChanged.AddListener(OnSearchQueryChanged);
            searchInputField.onSubmit.AddListener(OnSearchSubmitted);
        }

        if (searchResultsContainer != null)
        {
            VerticalLayoutGroup layout = searchResultsContainer.GetComponent<VerticalLayoutGroup>();
            if (layout == null)
                layout = searchResultsContainer.gameObject.AddComponent<VerticalLayoutGroup>();

            layout.childControlWidth = true;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.spacing = 2f;
            layout.padding = new RectOffset(4, 4, 4, 4);

            ContentSizeFitter fitter = searchResultsContainer.GetComponent<ContentSizeFitter>();
            if (fitter == null)
                fitter = searchResultsContainer.gameObject.AddComponent<ContentSizeFitter>();

            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            searchResultsContainer.gameObject.SetActive(false);
        }
    }

    private void OnSearchQueryChanged(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            HideSearchResults();
            return;
        }

        List<SearchMatch> matches = FindMatchingParts(query.Trim());
        PopulateSearchDropdown(matches);
    }

    private void OnSearchSubmitted(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return;

        List<SearchMatch> matches = FindMatchingParts(query.Trim());
        if (matches.Count > 0)
        {
            SelectPartFromSearch(matches[0]);
        }
    }

    private List<SearchMatch> FindMatchingParts(string query)
    {
        List<SearchMatch> matches = new List<SearchMatch>();

        foreach (MeshRenderer mr in allPartRenderers)
        {
            if (mr == null) continue;

            string objName = mr.gameObject.name;
            string displayName = GetDisplayName(objName);
            string shortName = "";
            string regionGroup = "";
            string subgroup = "";

            if (TryGetMetadataForObject(objName, out PartMetadata meta))
            {
                shortName = meta.shortName ?? "";
                regionGroup = meta.regionGroup ?? "";
                subgroup = meta.subgroupOrGyrus ?? "";
            }

            int priority = GetMatchPriority(query, displayName, shortName, objName, regionGroup, subgroup);
            if (priority > 0)
            {
                matches.Add(new SearchMatch
                {
                    renderer = mr,
                    displayName = displayName,
                    shortName = shortName,
                    priority = priority
                });
            }
        }

        matches.Sort((a, b) =>
        {
            int cmp = a.priority.CompareTo(b.priority);
            return cmp != 0 ? cmp : string.Compare(a.displayName, b.displayName, StringComparison.OrdinalIgnoreCase);
        });

        if (matches.Count > maxSearchResults)
            matches.RemoveRange(maxSearchResults, matches.Count - maxSearchResults);

        return matches;
    }

    private int GetMatchPriority(string query, string fullName, string shortName, string objName, string region, string subgroup)
    {
        if (StartsWithIgnoreCase(fullName, query) || StartsWithIgnoreCase(shortName, query) || StartsWithIgnoreCase(objName, query))
            return 1;

        if (ContainsIgnoreCase(fullName, query) || ContainsIgnoreCase(shortName, query) || ContainsIgnoreCase(objName, query))
            return 2;

        if (ContainsIgnoreCase(region, query) || ContainsIgnoreCase(subgroup, query))
            return 3;

        return 0;
    }

    private bool StartsWithIgnoreCase(string source, string value)
    {
        return !string.IsNullOrEmpty(source) && source.StartsWith(value, StringComparison.OrdinalIgnoreCase);
    }

    private bool ContainsIgnoreCase(string source, string value)
    {
        return !string.IsNullOrEmpty(source) && source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void PopulateSearchDropdown(List<SearchMatch> matches)
    {
        if (searchResultsContainer == null) return;

        for (int i = searchResultsContainer.childCount - 1; i >= 0; i--)
        {
            Destroy(searchResultsContainer.GetChild(i).gameObject);
        }

        if (matches.Count == 0)
        {
            searchResultsContainer.gameObject.SetActive(false);
            return;
        }

        searchResultsContainer.gameObject.SetActive(true);

        foreach (SearchMatch match in matches)
        {
            GameObject btnObj = new GameObject("ResultItem", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            btnObj.transform.SetParent(searchResultsContainer, false);

            LayoutElement layoutElem = btnObj.GetComponent<LayoutElement>();
            layoutElem.preferredHeight = 34f;

            Image bg = btnObj.GetComponent<Image>();
            bg.color = new Color(0.11f, 0.14f, 0.19f, 0.96f);

            Button btn = btnObj.GetComponent<Button>();
            ColorBlock colors = btn.colors;
            colors.normalColor = new Color(0.11f, 0.14f, 0.19f, 0.96f);
            colors.highlightedColor = new Color(0.15f, 0.45f, 0.65f, 1f);
            colors.pressedColor = new Color(0.1f, 0.65f, 0.85f, 1f);
            btn.colors = colors;

            GameObject labelObj = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelObj.transform.SetParent(btnObj.transform, false);

            RectTransform labelRect = labelObj.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(10f, 2f);
            labelRect.offsetMax = new Vector2(-10f, -2f);

            TextMeshProUGUI labelText = labelObj.GetComponent<TextMeshProUGUI>();
            if (selectedPartText != null && selectedPartText.font != null)
                labelText.font = selectedPartText.font;

            labelText.fontSize = 15f;
            labelText.color = Color.white;
            labelText.alignment = TextAlignmentOptions.MidlineLeft;
            labelText.textWrappingMode = TextWrappingModes.NoWrap;
            labelText.overflowMode = TextOverflowModes.Ellipsis;
            labelText.text = string.IsNullOrEmpty(match.shortName)
                ? match.displayName
                : $"{match.displayName} ({match.shortName})";

            SearchMatch capturedMatch = match;
            btn.onClick.AddListener(() => SelectPartFromSearch(capturedMatch));
        }
    }

    private void SelectPartFromSearch(SearchMatch match)
    {
        if (match.renderer == null) return;

        if (!isPartSelectMode)
        {
            isPartSelectMode = true;
            ApplyModeState();
        }

        OnPartSelected(match.renderer);

        if (searchInputField != null)
            searchInputField.SetTextWithoutNotify(match.displayName);

        HideSearchResults();

        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(null);
    }

    private void HideSearchResults()
    {
        if (searchResultsContainer != null)
            searchResultsContainer.gameObject.SetActive(false);
    }

    public void ToggleSelectionMode()
    {
        isPartSelectMode = !isPartSelectMode;
        ApplyModeState();
    }

    private void ApplyModeState()
    {
        currentSelectedRenderer = null;
        CurrentSelectedDisplayName = "";
        CurrentSelectedMetadata = null;
        ApplyVisualizationState();

        if (wholeModelCollider != null) wholeModelCollider.enabled = !isPartSelectMode;
        if (wholeModelGrab != null) wholeModelGrab.enabled = !isPartSelectMode;

        if (modeButtonText != null)
            modeButtonText.text = isPartSelectMode ? "Mode: Select Part" : "Mode: Whole Model";

        if (selectedPartText != null)
            selectedPartText.text = isPartSelectMode ? "Point ray & click to select a part" : "Whole Model Mode";

        OnPartSelectionChanged?.Invoke("", null);
    }

    private void OnPartSelected(MeshRenderer targetRenderer)
    {
        if (!isPartSelectMode || targetRenderer == null) return;

        currentSelectedRenderer = targetRenderer;
        CurrentSelectedDisplayName = GetDisplayName(targetRenderer.gameObject.name);
        TryGetMetadataForObject(targetRenderer.gameObject.name, out PartMetadata meta);
        CurrentSelectedMetadata = meta;

        ApplyVisualizationState();

        if (selectedPartText != null)
            selectedPartText.text = CurrentSelectedDisplayName;

        OnPartSelectionChanged?.Invoke(CurrentSelectedDisplayName, CurrentSelectedMetadata);
    }

    private void ApplyVisualizationState()
    {
        bool hasSelection = (currentSelectedRenderer != null);

        foreach (MeshRenderer mr in allPartRenderers)
        {
            if (mr == null) continue;

            bool isSelected = hasSelection && (mr == currentSelectedRenderer);

            if (!hasSelection)
            {
                mr.enabled = true;
                RestoreOriginalMaterials(mr);
                SetPartInteractionEnabled(mr, isPartSelectMode);
                continue;
            }

            if (isSelected)
            {
                mr.enabled = true;
                SetPartInteractionEnabled(mr, isPartSelectMode);

                if (isHighlightEnabled)
                {
                    Material[] highlightArray = new Material[originalMaterials[mr].Length];
                    for (int i = 0; i < highlightArray.Length; i++)
                        highlightArray[i] = highlightMaterial;
                    mr.materials = highlightArray;
                }
                else
                {
                    RestoreOriginalMaterials(mr);
                }
                continue;
            }

            switch (surroundingsMode)
            {
                case SurroundingsMode.Normal:
                    mr.enabled = true;
                    RestoreOriginalMaterials(mr);
                    SetPartInteractionEnabled(mr, isPartSelectMode);
                    break;

                case SurroundingsMode.Transparent:
                    mr.enabled = true;
                    ApplyGhostMaterials(mr);
                    SetPartInteractionEnabled(mr, isPartSelectMode);
                    break;

                case SurroundingsMode.Isolate:
                    mr.enabled = false;
                    SetPartInteractionEnabled(mr, false);
                    break;
            }
        }
    }

    private void SetPartInteractionEnabled(MeshRenderer mr, bool enabled)
    {
        if (partColliderMap.TryGetValue(mr, out Collider col) && col != null)
            col.enabled = enabled;

        if (partInteractableMap.TryGetValue(mr, out XRSimpleInteractable interactable) && interactable != null)
            interactable.enabled = enabled;
    }

    private void RestoreOriginalMaterials(MeshRenderer mr)
    {
        if (originalMaterials.TryGetValue(mr, out Material[] orig))
            mr.materials = orig;
    }

    private void ApplyGhostMaterials(MeshRenderer mr)
    {
        if (!originalMaterials.TryGetValue(mr, out Material[] orig)) return;

        Material[] ghostArray = new Material[orig.Length];
        for (int i = 0; i < orig.Length; i++)
        {
            ghostArray[i] = GetOrCreateGhostMaterial(orig[i]);
        }
        mr.materials = ghostArray;
    }

    private Material GetOrCreateGhostMaterial(Material sourceMat)
    {
        if (sourceMat == null) return highlightMaterial;

        if (ghostMaterialCache.TryGetValue(sourceMat, out Material cached) && cached != null)
        {
            UpdateMaterialAlpha(cached, surroundingAlpha);
            return cached;
        }

        Material ghost = new Material(sourceMat);

        if (ghost.HasProperty("_Surface"))
        {
            ghost.SetFloat("_Surface", 1f);
            ghost.SetFloat("_Blend", 0f);
            ghost.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            ghost.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            ghost.SetFloat("_ZWrite", 0f);
            ghost.DisableKeyword("_ALPHATEST_ON");
            ghost.EnableKeyword("_ALPHABLEND_ON");
            ghost.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            ghost.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
        else
        {
            ghost.SetFloat("_Mode", 3f);
            ghost.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            ghost.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            ghost.SetInt("_ZWrite", 0);
            ghost.DisableKeyword("_ALPHATEST_ON");
            ghost.EnableKeyword("_ALPHABLEND_ON");
            ghost.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            ghost.renderQueue = 3000;
        }

        UpdateMaterialAlpha(ghost, surroundingAlpha);
        ghostMaterialCache[sourceMat] = ghost;
        return ghost;
    }

    private void UpdateMaterialAlpha(Material mat, float alpha)
    {
        if (mat.HasProperty("_BaseColor"))
        {
            Color c = mat.GetColor("_BaseColor");
            c.a = alpha;
            mat.SetColor("_BaseColor", c);
        }
        if (mat.HasProperty("_Color"))
        {
            Color c = mat.GetColor("_Color");
            c.a = alpha;
            mat.SetColor("_Color", c);
        }
    }

    private bool TryGetMetadataForObject(string objectName, out PartMetadata meta)
    {
        if (metadataLookup.TryGetValue(objectName, out meta))
            return true;

        int dotIndex = objectName.IndexOf('.');
        if (dotIndex > 0)
        {
            string baseName = objectName.Substring(0, dotIndex);
            if (metadataLookup.TryGetValue(baseName, out meta))
                return true;
        }

        meta = null;
        return false;
    }

    private string GetDisplayName(string objectName)
    {
        if (TryGetMetadataForObject(objectName, out PartMetadata meta) && !string.IsNullOrEmpty(meta.fullName))
            return meta.fullName;

        return FormatFallbackName(objectName);
    }

    private string FormatFallbackName(string rawName)
    {
        string clean = rawName.Replace("_", " ");
        int dotIndex = clean.IndexOf('.');
        if (dotIndex > 0)
            clean = clean.Substring(0, dotIndex);
        return clean.Trim();
    }

    public bool TryGetPartMetadata(string objectName, out PartMetadata metadata)
    {
        return TryGetMetadataForObject(objectName, out metadata);
    }
}