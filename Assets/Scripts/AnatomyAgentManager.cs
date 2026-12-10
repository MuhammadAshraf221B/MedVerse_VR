using System;
using System.Collections;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;
using TMPro;

public class AnatomyAgentManager : MonoBehaviour
{
    [Serializable]
    private class OllamaRequest
    {
        public string model;
        public string prompt;
        public bool stream;
        public bool think;
    }

    [Serializable]
    private class OllamaResponse
    {
        public string response;
    }

    [Header("References")]
    [SerializeField] private AnatomySelectionManager selectionManager;
    [SerializeField] private TMP_InputField agentQuestionInputField;
    [SerializeField] private TextMeshProUGUI selectedPartText;

    [Header("Local AI Agent (Ollama)")]
    [SerializeField] private string ollamaUrl = "http://localhost:11434/api/generate";
    [SerializeField] private string ollamaModel = "qwen3:4b";
    [TextArea(2, 5)]
    [SerializeField] private string systemInstruction = "You are a concise medical anatomy assistant. Answer clearly in 2 to 3 short sentences based on the selected anatomical structure.";

    private string currentPartName = "";
    private AnatomySelectionManager.PartMetadata currentPartMetadata;
    private string currentAgentAnswer = "";
    private Coroutine activeRequest;

    void Awake()
    {
        if (selectionManager == null)
            selectionManager = GetComponent<AnatomySelectionManager>();

        if (agentQuestionInputField != null)
            agentQuestionInputField.onSubmit.AddListener(OnQuestionSubmitted);
    }

    void OnEnable()
    {
        if (selectionManager != null)
            selectionManager.OnPartSelectionChanged += HandlePartSelectionChanged;
    }

    void OnDisable()
    {
        if (selectionManager != null)
            selectionManager.OnPartSelectionChanged -= HandlePartSelectionChanged;
    }

    private void HandlePartSelectionChanged(string displayName, AnatomySelectionManager.PartMetadata metadata)
    {
        if (activeRequest != null)
        {
            StopCoroutine(activeRequest);
            activeRequest = null;
        }

        currentPartName = displayName ?? "";
        currentPartMetadata = metadata;
        currentAgentAnswer = "";

        if (agentQuestionInputField != null)
            agentQuestionInputField.text = "";

        if (!string.IsNullOrEmpty(currentPartName) && selectedPartText != null)
            selectedPartText.text = currentPartName;
    }

    public void OnQuestionSubmitted(string question)
    {
        if (string.IsNullOrWhiteSpace(question)) return;

        if (string.IsNullOrEmpty(currentPartName))
        {
            if (selectedPartText != null)
                selectedPartText.text = "Select a part first before asking the agent.";
            return;
        }

        if (activeRequest != null)
            StopCoroutine(activeRequest);

        currentAgentAnswer = "Thinking...";
        RefreshDisplayText();

        string prompt = BuildPromptWithMetadata(currentPartName, currentPartMetadata, question.Trim());
        activeRequest = StartCoroutine(SendPromptToOllama(prompt));

        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(null);
    }

    private string BuildPromptWithMetadata(string displayName, AnatomySelectionManager.PartMetadata meta, string userQuestion)
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine(systemInstruction);
        sb.AppendLine();
        sb.AppendLine($"Selected Anatomical Part: {displayName}");

        if (meta != null)
        {
            if (!string.IsNullOrEmpty(meta.shortName)) sb.AppendLine($"Short Name: {meta.shortName}");
            if (!string.IsNullOrEmpty(meta.regionGroup)) sb.AppendLine($"Region Group: {meta.regionGroup}");
            if (!string.IsNullOrEmpty(meta.subgroupOrGyrus)) sb.AppendLine($"Subgroup / Gyrus: {meta.subgroupOrGyrus}");
            if (!string.IsNullOrEmpty(meta.side)) sb.AppendLine($"Side: {meta.side}");
        }

        sb.AppendLine();
        sb.AppendLine($"User Question: {userQuestion}");
        sb.Append("Answer:");
        return sb.ToString();
    }

    private IEnumerator SendPromptToOllama(string finalPrompt)
    {
        OllamaRequest payload = new OllamaRequest
        {
            model = ollamaModel,
            prompt = finalPrompt,
            stream = false,
            think = false
        };

        string jsonBody = JsonUtility.ToJson(payload);
        byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonBody);

        using (UnityWebRequest request = new UnityWebRequest(ollamaUrl, "POST"))
        {
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            request.timeout = 60;

            yield return request.SendWebRequest();

            if (request.result == UnityWebRequest.Result.Success)
            {
                try
                {
                    OllamaResponse parsed = JsonUtility.FromJson<OllamaResponse>(request.downloadHandler.text);
                    string cleanResponse = CleanResponseText(parsed.response);
                    currentAgentAnswer = !string.IsNullOrWhiteSpace(cleanResponse)
                        ? cleanResponse
                        : "No response text returned from model.";
                }
                catch (Exception ex)
                {
                    currentAgentAnswer = $"Parse error: {ex.Message}";
                }
            }
            else
            {
                currentAgentAnswer = $"Connection error ({request.error}). Make sure Ollama is running and model '{ollamaModel}' is installed.";
            }

            RefreshDisplayText();
            activeRequest = null;
        }
    }

    private string CleanResponseText(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        string withoutThink = Regex.Replace(raw, @"<think>[\s\S]*?</think>", "", RegexOptions.IgnoreCase);
        return withoutThink.Trim();
    }

    private void RefreshDisplayText()
    {
        if (selectedPartText == null || string.IsNullOrEmpty(currentPartName)) return;

        if (string.IsNullOrEmpty(currentAgentAnswer))
        {
            selectedPartText.text = currentPartName;
        }
        else
        {
            selectedPartText.text = $"{currentPartName}\n<color=#8CE8FF>agent answer:</color> {currentAgentAnswer}";
        }
    }
}