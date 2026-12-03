using ChatGPT.API.Framework;
using LinePutScript;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows;
using VPet_Simulator.Windows.Interface;
using System.Net.Http;
using System.Net;
using System.Runtime.CompilerServices;

namespace VPet.Plugin.ChatGPTPlugin
{
    public class ChatGPTPlugin : MainPlugin
    {
        internal const string OpenAIChatCompletionsUrl = "https://api.openai.com/v1/chat/completions";
        internal const string BigModelChatCompletionsUrl = "https://open.bigmodel.cn/api/paas/v4/chat/completions";
        internal const string DeepSeekChatCompletionsUrl = "https://api.deepseek.com/chat/completions";
        internal const string GeminiChatCompletionsUrl = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions";

        private static readonly ConditionalWeakTable<Completions, object> openAIRequests = new();

        static ChatGPTPlugin()
        {
            var resolver = new DefaultContractResolver();
            var messageContract = (JsonObjectContract)resolver.ResolveContract(typeof(Message));
            messageContract.Properties[nameof(Message.reasoning_content)].ShouldSerialize =
                message => !string.IsNullOrEmpty(((Message)message).reasoning_content);

            // 框架在流式和非流式请求中共用此序列化器，配置文件仍保留 max_tokens。
            var completionContract = (JsonObjectContract)resolver.ResolveContract(typeof(Completions));
            var properties = completionContract.Properties;
            var maxTokens = properties[nameof(Completions.max_tokens)];
            maxTokens.ShouldSerialize = request => !openAIRequests.TryGetValue((Completions)request, out _);
            properties.AddProperty(new JsonProperty
            {
                PropertyName = "max_completion_tokens",
                PropertyType = maxTokens.PropertyType,
                DeclaringType = typeof(Completions),
                ValueProvider = maxTokens.ValueProvider,
                Readable = true,
                ShouldSerialize = request => openAIRequests.TryGetValue((Completions)request, out _)
            });
            properties[nameof(Completions.thinking)].ShouldSerialize = maxTokens.ShouldSerialize;
#pragma warning disable CS0612 // 类型或成员已过时
            properties[nameof(Completions.frequency_penalty)].ShouldSerialize = maxTokens.ShouldSerialize;
            properties[nameof(Completions.presence_penalty)].ShouldSerialize = maxTokens.ShouldSerialize;
#pragma warning restore CS0612 // 类型或成员已过时
            properties[nameof(Completions.temperature)].ShouldSerialize = request =>
                !openAIRequests.TryGetValue((Completions)request, out _) || ((Completions)request).reasoning_effort == "none";
            ChatGPTClient.JsonSerializerSettings.ContractResolver = resolver;
        }

        public ChatGPTPlugin(IMainWindow mainwin) : base(mainwin) { }
        public ChatGPTClient CGPTClient;
        public string ChatGPTSettingPath;
        public override void LoadPlugin()
        {
            ChatGPTSettingPath = ExtensionValue.BaseDirectory + $"\\ChatGPTSetting{MW.PrefixSave}.json";
            if (File.Exists(ChatGPTSettingPath))
                CGPTClient = ChatGPTClient.Load(File.ReadAllText(ChatGPTSettingPath));
            if (CGPTClient != null)
            {
                CGPTClient.WebProxy = WebProxy;
                ApplyProviderSettings(CGPTClient);
            }
            if (!string.IsNullOrWhiteSpace(WebProxy))
            {
                CGPTClient.Proxy = new HttpClientHandler()
                {
                    Proxy = new WebProxy(WebProxy),
                    UseProxy = true
                };
            }
            MW.TalkAPI.Add(new ChatGPTTalkAPI(this));
            var menuItem = new MenuItem()
            {
                Header = "ChatGPTAPI",
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            menuItem.Click += (s, e) => { Setting(); };
            MW.Main.ToolBar.MenuMODConfig.Items.Add(menuItem);

        }
        public override void Save()
        {
            if (CGPTClient != null)
            {
                // 配置文件保留显式 null，避免重载时恢复属性的默认值。
                File.WriteAllText(ChatGPTSettingPath, JsonConvert.SerializeObject(CGPTClient,
                    new JsonSerializerSettings { NullValueHandling = NullValueHandling.Include }));
            }
        }

        internal static bool IsGPT6Preset(string model) =>
            model is "gpt-6-luna" or "gpt-6.1-terra" or "gpt-6.2-sol" or "gpt-6.2-astra";

        internal static bool RequiresBigModelThinking(string model) =>
            model is "glm-5.4" or "glm-5.3" or "glm-5.3-flash" or "glm-5.3-flashx";

        internal static void ApplyProviderSettings(ChatGPTClient client)
        {
            if (!Uri.TryCreate(client.APIUrl, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps || !client.Completions.TryGetValue("vpet", out var completion))
                return;

            var path = uri.AbsolutePath.TrimEnd('/');
            if (uri.Host == "api.openai.com" && path == "/v1/chat/completions"
                && (IsGPT6Preset(completion.model) || completion.model is "gpt-5.6-sol" or "gpt-5.6-terra" or "gpt-5.6-luna"))
            {
                openAIRequests.GetOrCreateValue(completion);
                completion.reasoning_effort = completion.reasoning_effort switch
                {
                    "none" when completion.model is not ("gpt-6.2-sol" or "gpt-6.2-astra") => "none",
                    "low" or "medium" or "high" or "xhigh" or "max" => completion.reasoning_effort,
                    _ => completion.model == "gpt-6-luna" ? "none" : "low"
                };
            }
            else if (uri.Host == "open.bigmodel.cn" && path == "/api/paas/v4/chat/completions"
                && RequiresBigModelThinking(completion.model))
            {
                if (completion.thinking?.type != "enabled" || completion.reasoning_effort is not ("low" or "high" or "max"))
                    completion.reasoning_effort = "low";
                completion.thinking = new Completions.Thinking { type = "enabled" };
                if (completion.temperature is double temperature)
                    completion.temperature = Math.Clamp(temperature, 0, 1);
            }
            else if (uri.Host == "api.deepseek.com" && path is "/chat/completions" or "/v1/chat/completions")
            {
                if (completion.model is "deepseek-chat" or "deepseek-reasoner")
                {
                    completion.thinking = new Completions.Thinking
                    {
                        type = completion.model == "deepseek-reasoner" ? "enabled" : "disabled"
                    };
                    completion.model = "deepseek-flash";
                }
            }
            else if (uri.Host == "generativelanguage.googleapis.com" && path is "/v1beta/openai" or "/v1beta/openai/chat/completions")
            {
                if (path == "/v1beta/openai")
                    client.APIUrl = new UriBuilder(uri) { Path = path + "/chat/completions" }.Uri.AbsoluteUri;
                completion.thinking = null;
#pragma warning disable CS0612 // 类型或成员已过时
                completion.frequency_penalty = null;
                completion.presence_penalty = null;
#pragma warning restore CS0612 // 类型或成员已过时
                if (completion.model is "gemini-4-carbon" or "gemini-4-neon" or "gemini-4-hydrogen" or "gemini-3.8-flash")
                {
                    completion.reasoning_effort = completion.reasoning_effort switch
                    {
                        "low" or "medium" or "high" => completion.reasoning_effort,
                        "xhigh" when completion.model is "gemini-4-neon" or "gemini-4-hydrogen" => "xhigh",
                        _ => null
                    };
                }
            }
        }
        public override void Setting()
        {
            new winSetting(this).ShowDialog();
        }
        public override string PluginName => "ChatGPT";
        /// <summary>
        /// 是否在聊天位置显示Token数量
        /// </summary>
        public bool ShowToken
        {
            get => !MW.Set["CGPT"][(gbol)"noshowtoken"];
            set => MW.Set["CGPT"][(gbol)"noshowtoken"] = !value;
        }
        /// <summary>
        /// 保留的历史数量
        /// </summary>
        public int KeepHistory
        {
            get => MW.Set["CGPT"].GetInt("keephistory", 20);
            set => MW.Set["CGPT"][(gint)"keephistory"] = value;
        }
        /// <summary>
        /// Web
        /// </summary>
        public string WebProxy
        {
            get => MW.Set["CGPT"].GetString("webproxy", "");
            set => MW.Set["CGPT"][(gstr)"webproxy"] = value;
        }
        /// <summary>
        /// 流式说话开关
        /// </summary>
        public bool UseStream
        {
            get => !MW.Set["CGPT"][(gbol)"nostream"];
            set => MW.Set["CGPT"][(gbol)"nostream"] = !value;
        }

    }
}
