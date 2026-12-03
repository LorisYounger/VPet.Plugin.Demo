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

namespace VPet.Plugin.ChatGPTPlugin
{
    public class ChatGPTPlugin : MainPlugin
    {
        internal const string GeminiChatCompletionsUrl = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions";

        static ChatGPTPlugin()
        {
            var resolver = new DefaultContractResolver();
            var messageContract = (JsonObjectContract)resolver.ResolveContract(typeof(Message));
            messageContract.Properties[nameof(Message.reasoning_content)].ShouldSerialize =
                message => !string.IsNullOrEmpty(((Message)message).reasoning_content);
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
                if (CGPTClient.Completions.TryGetValue("vpet", out var completion))
                {
                    if (completion.model == "deepseek-chat")
                    {//旧版本更新
                        completion.model = "deepseek-v4-flash";
                    }
                    else if (completion.model == "deepseek-reasoner")
                    {
                        completion.model = "deepseek-v4-flash";
                        completion.thinking = new Completions.Thinking() { type = "enabled" };
                    }
                }
                ApplyGeminiSettings(CGPTClient);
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

        internal static bool ApplyGeminiSettings(ChatGPTClient client)
        {
            if (!Uri.TryCreate(client.APIUrl, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps || uri.Host != "generativelanguage.googleapis.com")
                return false;

            var path = uri.AbsolutePath.TrimEnd('/');
            if (path == "/v1beta/openai")
                client.APIUrl = new UriBuilder(uri) { Path = path + "/chat/completions" }.Uri.AbsoluteUri;
            else if (path != "/v1beta/openai/chat/completions")
                return false;

            if (client.Completions.TryGetValue("vpet", out var completion))
            {
                completion.thinking = null;
#pragma warning disable CS0612 // 类型或成员已过时
                completion.frequency_penalty = null;
                completion.presence_penalty = null;
#pragma warning restore CS0612 // 类型或成员已过时
            }
            return true;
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
