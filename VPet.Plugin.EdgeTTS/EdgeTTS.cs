using System;
using System.Threading.Tasks;
using VPet_Simulator.Windows.Interface;
using EdgeTTS;
using LinePutScript.Converter;
using LinePutScript;
using System.IO;
using VPet_Simulator.Core;
using System.Windows.Controls;
using System.Windows;
using System.Windows.Threading;
using LinePutScript.Localization.WPF;

namespace VPet.Plugin.VPetTTS
{
    public class EdgeTTS : MainPlugin
    {
        public EdgeTTSClient etts;
        public Setting Set;
        public EdgeTTS(IMainWindow mainwin) : base(mainwin)
        {
            etts = new EdgeTTSClient();
        }
        public override void LoadPlugin()
        {
            Set = LPSConvert.DeserializeObject<Setting>(MW.Set["EdgeTTS"]);
            //旧配置里没有这一节，补一份默认值免得后面到处判空
            if (Set.TextFilter == null)
                Set.TextFilter = new TextFilterSetting();

            //根据当前语言选择合适的默认发音人
            if (string.IsNullOrEmpty(Set.Speaker))
                if ("EdgeTTSSpeaker".Translate() == "EdgeTTSSpeaker")
                    Set.Speaker = "en-US-AnaNeural";
                else
                    Set.Speaker = "EdgeTTSSpeaker".Translate();

            Directory.CreateDirectory(Path.Combine(GraphCore.CachePath, "voice"));
            MW.Main.SayProcess.Add(GenerateSpeech);

            MenuItem modset = MW.Main.ToolBar.MenuMODConfig;
            modset.Visibility = Visibility.Visible;
            var menuItem = new MenuItem()
            {
                Header = "EdgeTTS",
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            menuItem.Click += (s, e) => { Setting(); };
            modset.Items.Add(menuItem);
        }
        //public override void LoadDIY()
        //{
        //    MW.Main.ToolBar.AddMenuButton(VPet_Simulator.Core.ToolBar.MenuType.DIY, "EdgeTTS", Setting);
        //}
        private volatile SayInfo latestSpeech;

        private async void GenerateSpeech(SayInfo speech)
        {
            latestSpeech = speech;
            if (!Set.Enable)
                return;

            var main = MW.Main;
            try
            {
                var voice = await Task.Run(async () =>
                {
                    var text = SpeechTextFilter.Apply(await speech.GetSayText(), Set.TextFilter);
                    if (string.IsNullOrWhiteSpace(text))
                        return null;

                    var speaker = Set.Speaker;
                    var pitch = Set.PitchStr;
                    var rate = Set.RateStr;
                    var key = Sub.GetHashCode($"{speaker}\n{pitch}\n{rate}\n{text}");
                    var path = Path.Combine(GraphCore.CachePath, "voice", $"{key:X}.mp3");
                    if (File.Exists(path))
                        return new Uri(path);

                    using var client = new EdgeTTSClient();
                    var result = await client.SynthesisAsync(text, speaker, pitch, rate).WaitAsync(TimeSpan.FromSeconds(30));
                    using var audio = result.Data;
                    if (result.Code != ResultCode.Success || audio == null || audio.Length == 0)
                        return null;

                    // 写完才发布缓存，避免同时说同一句时读到未写完的 MP3。
                    var temporaryPath = path + $".{Guid.NewGuid():N}.tmp";
                    try
                    {
                        using (var file = File.Create(temporaryPath))
                        {
                            audio.Position = 0;
                            await audio.CopyToAsync(file);
                        }
                        File.Move(temporaryPath, path);
                    }
                    catch (IOException) when (File.Exists(path))
                    {
                    }
                    finally
                    {
                        File.Delete(temporaryPath);
                    }
                    return new Uri(path);
                }).ConfigureAwait(false);

                if (voice == null || latestSpeech != speech)
                    return;

                await main.Dispatcher.InvokeAsync(() =>
                {
                    if (latestSpeech != speech || !Set.Enable)
                        return;

                    var display = main.DisplayType;
                    bool sameGraph = string.Equals(display.Name, speech.GraphName, StringComparison.OrdinalIgnoreCase);
                    if (sameGraph && display.Animat == GraphInfo.AnimatType.A_Start)
                    {
                        main.PlayVoice(voice);
                    }
                    else if (main.MsgBar is MessageBar { Visibility: Visibility.Visible } bar)
                    {
                        bool showingText = speech is SayInfoWithOutStream message && bar.ShowTimer.Enabled &&
                            message.Text.StartsWith(bar.TText.Text, StringComparison.Ordinal);
                        bool showingStream = speech is SayInfoWithStream && sameGraph &&
                            display.Animat == GraphInfo.AnimatType.B_Loop && !bar.EndTimer.Enabled;
                        if (showingText || showingStream)
                            main.PlayVoice(voice);
                    }
                }, DispatcherPriority.Background);
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
            }
        }

        public winSetting winSetting;
        public override void Setting()
        {
            if (winSetting == null)
            {
                winSetting = new winSetting(this);
                winSetting.Show();
            }
            else
            {
                winSetting.Topmost = true;
            }
        }
        public override string PluginName => "EdgeTTS";
    }
}
