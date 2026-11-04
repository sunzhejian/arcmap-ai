using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ArcMapAI
{
    internal sealed class ModelProfile
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ArcMapAI.LlmSettings.v1");

        public string Id { get; set; }
        public string ApiBase { get; set; }
        public string Model { get; set; }
        public string DisplayName { get; set; }
        public string ApiKeyProtected { get; set; }
        public bool FullUrl { get; set; }
        public bool SendTemperature { get; set; }
        public double Temperature { get; set; }
        public string ThinkingMode { get; set; }
        public string ReasoningEffort { get; set; }

        public ModelProfile()
        {
            Id = Guid.NewGuid().ToString("N");
            ApiBase = "https://api.minimaxi.com/v1";
            Model = "MiniMax-M3";
            DisplayName = "";
            ApiKeyProtected = "";
            FullUrl = false;
            SendTemperature = false;
            Temperature = 0.1;
            ThinkingMode = ThinkingRequest.ModeAuto;
            ReasoningEffort = ThinkingRequest.EffortMedium;
        }

        public string Label
        {
            get { return String.IsNullOrWhiteSpace(DisplayName) ? Model : DisplayName; }
        }

        public string GetApiKey()
        {
            if (String.IsNullOrWhiteSpace(ApiKeyProtected))
                return "";
            try
            {
                byte[] decrypted = ProtectedData.Unprotect(Convert.FromBase64String(ApiKeyProtected), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(decrypted);
            }
            catch { return ""; }
        }

        public void SetApiKey(string plainApiKey)
        {
            if (String.IsNullOrEmpty(plainApiKey))
                return;
            byte[] encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(plainApiKey), Entropy, DataProtectionScope.CurrentUser);
            ApiKeyProtected = Convert.ToBase64String(encrypted);
        }
    }

    internal sealed class LlmSettings
    {
        // Legacy fields are retained so existing v0.1 settings migrate without losing the Key.
        public string ApiBase { get; set; }
        public string Model { get; set; }
        public string ApiKeyProtected { get; set; }
        public string ActiveModelId { get; set; }
        public List<ModelProfile> Models { get; set; }

        public LlmSettings()
        {
            ApiBase = "https://api.minimaxi.com/v1";
            Model = "MiniMax-M3";
            ApiKeyProtected = "";
            ActiveModelId = "";
            Models = new List<ModelProfile>();
        }

        public static string SettingsFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ArcMapAI", "settings.json"); }
        }

        public static LlmSettings Load()
        {
            LlmSettings settings = new LlmSettings();
            try
            {
                if (File.Exists(SettingsFile))
                {
                    var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
                    settings = serializer.Deserialize<LlmSettings>(File.ReadAllText(SettingsFile, Encoding.UTF8)) ?? settings;
                }
            }
            catch { }
            settings.Normalize();
            return settings;
        }

        public ModelProfile GetActiveProfile()
        {
            Normalize();
            foreach (ModelProfile profile in Models)
            {
                if (profile.Id == ActiveModelId)
                    return profile;
            }
            ActiveModelId = Models[0].Id;
            return Models[0];
        }

        public void Save(string plainApiKey)
        {
            ModelProfile active = GetActiveProfile();
            active.SetApiKey(plainApiKey);
            ApiBase = active.ApiBase;
            Model = active.Model;
            ApiKeyProtected = active.ApiKeyProtected;
            string directory = Path.GetDirectoryName(SettingsFile);
            Directory.CreateDirectory(directory);
            string temporary = SettingsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonUtil.Serialize(this), new UTF8Encoding(false));
                if (File.Exists(SettingsFile))
                    File.Replace(temporary, SettingsFile, null, true);
                else
                    File.Move(temporary, SettingsFile);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        public string GetApiKey()
        {
            return GetActiveProfile().GetApiKey();
        }

        public string ChatCompletionsEndpoint
        {
            get
            {
                ModelProfile profile = GetActiveProfile();
                string value = (profile.ApiBase ?? "").Trim();
                if (profile.FullUrl || value.TrimEnd('/').EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
                    return value;
                return value.TrimEnd('/') + "/chat/completions";
            }
        }

        private void Normalize()
        {
            if (Models == null) Models = new List<ModelProfile>();
            if (Models.Count == 0)
            {
                Models.Add(new ModelProfile
                {
                    ApiBase = String.IsNullOrWhiteSpace(ApiBase) ? "https://api.minimaxi.com/v1" : ApiBase,
                    Model = String.IsNullOrWhiteSpace(Model) ? "MiniMax-M3" : Model,
                    ApiKeyProtected = ApiKeyProtected ?? "",
                    DisplayName = ""
                });
            }
            foreach (ModelProfile profile in Models)
            {
                if (String.IsNullOrWhiteSpace(profile.Id)) profile.Id = Guid.NewGuid().ToString("N");
                if (String.IsNullOrWhiteSpace(profile.ApiBase)) profile.ApiBase = "https://api.minimaxi.com/v1";
                if (String.IsNullOrWhiteSpace(profile.Model)) profile.Model = "MiniMax-M3";
                if (profile.DisplayName == null) profile.DisplayName = "";
                if (profile.ApiKeyProtected == null) profile.ApiKeyProtected = "";
                profile.ThinkingMode = ThinkingRequest.NormalizeMode(profile.ThinkingMode);
                profile.ReasoningEffort = ThinkingRequest.NormalizeEffort(profile.ReasoningEffort);
            }
            bool activeExists = false;
            foreach (ModelProfile profile in Models) activeExists |= profile.Id == ActiveModelId;
            if (!activeExists) ActiveModelId = Models[0].Id;
        }
    }
}
