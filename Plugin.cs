using System;
using System.Collections.Generic;
using System.Composition;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ArchiSteamFarm.Core;
using ArchiSteamFarm.Plugins.Interfaces;
using ArchiSteamFarm.Steam;
using ArchiSteamFarm.Steam.Interaction;
using ArchiSteamFarm.Steam.Security;

namespace ASFCommentPlugin;

[Export(typeof(IPlugin))]
public sealed class Plugin : IBotCommand {
 private static readonly Random Rng = new();
 public string Name => nameof(Plugin);
 public Version Version => typeof(Plugin).Assembly.GetName().Version ?? new Version(1, 0, 0, 0);

 public Task OnLoaded(CancellationToken cancellationToken = default) {
  ASF.ArchiLogger.LogGenericInfo("ASFCommentPlugin загружен! Команда: comment <бот/ASF> <SteamID64> [текст]");
  return Task.CompletedTask;
 }

 public async Task<string?> OnBotCommand(Bot bot, EBotUserAccess access, string message, string[] args, ulong steamID = 0, CancellationToken cancellationToken = default) {
  if ((steamID != 0 && access < EBotUserAccess.Master) || args.Length < 3 || !args[0].Equals("comment", StringComparison.OrdinalIgnoreCase)) {
   return null;
  }

  HashSet<Bot>? bots = Bot.GetBots(args[1]);
  if (bots == null || bots.Count == 0) {
   return $"Бот {args[1]} не найден!";
  }

  if (!ulong.TryParse(args[2], out ulong targetId)) {
   return "Неверный SteamID64!";
  }

  string? customText = args.Length > 3 ? string.Join(" ", args.Skip(3)) : null;
  string[] fileComments = File.Exists("comments.txt")
   ? File.ReadAllLines("comments.txt").Where(l => !string.IsNullOrWhiteSpace(l)).ToArray()
   : Array.Empty<string>();

  if (string.IsNullOrWhiteSpace(customText) && fileComments.Length == 0) {
   return "Укажи текст в команде или создай файл comments.txt в папке ASF!";
  }

  List<string> results = new();
  int index = 0;

  foreach (Bot currentBot in bots) {
   index++;
   if (!currentBot.IsConnectedAndLoggedOn) {
    results.Add($"[{currentBot.BotName}] Не в сети.");
    continue;
   }

   string textToSend = !string.IsNullOrWhiteSpace(customText)
    ? customText
    : fileComments[Rng.Next(fileComments.Length)];

   string res = await PostCommentAsync(currentBot, targetId, textToSend);
   results.Add($"[{currentBot.BotName}] {res} (\"{textToSend}\")");

   if (index < bots.Count) {
    int delaySec = Rng.Next(35, 56);
    ASF.ArchiLogger.LogGenericInfo($"Пауза {delaySec} сек. перед следующим ботом...");
    await Task.Delay(delaySec * 1000, cancellationToken);
   }
  }

  return string.Join(Environment.NewLine, results);
 }

 private static async Task<string> PostCommentAsync(object bot, ulong targetId, string text) {
  try {
   Uri communityUri = new UriBuilder("https", "steamcommunity.com", 443).Uri;
   Uri profileUri = new UriBuilder("https", "steamcommunity.com", 443, $"profiles/{targetId}/").Uri;
   Uri postUri = new UriBuilder("https", "steamcommunity.com", 443, $"comment/Profile/post/{targetId}/-1/").Uri;

   object? handler = bot.GetType().GetProperty("ArchiWebHandler", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(bot);
   object? webBrowser = handler?.GetType().GetProperty("WebBrowser", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(handler);
   CookieContainer? cookies = webBrowser?.GetType().GetProperty("CookieContainer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(webBrowser) as CookieContainer;

   if (cookies == null) {
    return "CookieContainer не найден.";
   }

   object? botConfig = bot.GetType().GetProperty("BotConfig", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(bot);
   IWebProxy? proxy = botConfig?.GetType().GetProperty("WebProxy", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(botConfig) as IWebProxy;

#pragma warning disable SYSLIB0014
   HttpWebRequest getReq = WebRequest.CreateHttp(profileUri);
#pragma warning restore SYSLIB0014
   getReq.CookieContainer = cookies;
   getReq.Proxy = proxy;
   getReq.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";
   using (WebResponse getResp = await getReq.GetResponseAsync()) { }

   string? sessionId = cookies.GetCookies(communityUri)["sessionid"]?.Value;
   if (string.IsNullOrEmpty(sessionId)) {
    return "Не получен sessionid (проверь прокси или статус сессии).";
   }

   string postBody = $"comment={Uri.EscapeDataString(text)}&count=6&sessionid={Uri.EscapeDataString(sessionId)}&feature2=-1";
   byte[] bodyBytes = Encoding.UTF8.GetBytes(postBody);

#pragma warning disable SYSLIB0014
   HttpWebRequest postReq = WebRequest.CreateHttp(postUri);
#pragma warning restore SYSLIB0014
   postReq.Method = "POST";
   postReq.ContentType = "application/x-www-form-urlencoded; charset=UTF-8";
   postReq.ContentLength = bodyBytes.Length;
   postReq.CookieContainer = cookies;
   postReq.Proxy = proxy;
   postReq.Referer = profileUri.AbsoluteUri;
   postReq.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";

   using (Stream reqStream = await postReq.GetRequestStreamAsync()) {
    await reqStream.WriteAsync(bodyBytes, 0, bodyBytes.Length);
   }

   using HttpWebResponse postResp = (HttpWebResponse)await postReq.GetResponseAsync();
   using StreamReader reader = new(postResp.GetResponseStream(), Encoding.UTF8);
   string raw = await reader.ReadToEndAsync();

   return raw.Contains("\"success\":true", StringComparison.OrdinalIgnoreCase)
    ? "Успешно отправлен!"
    : $"Ответ Steam ({(int)postResp.StatusCode}): {raw}";
  } catch (Exception ex) {
   return $"Ошибка: {ex.InnerException?.Message ?? ex.Message}";
  }
 }
}
