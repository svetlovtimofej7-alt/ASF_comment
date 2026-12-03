using System;
using System.Collections.Generic;
using System.Composition;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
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
  ASF.ArchiLogger.LogGenericInfo("ASFCommentPlugin загружен! Команды: comment <кол-во | бот | ASF> <SteamID64> [текст]");
  return Task.CompletedTask;
 }

 public async Task<string?> OnBotCommand(Bot bot, EBotUserAccess access, string message, string[] args, ulong steamID = 0, CancellationToken cancellationToken = default) {
  if ((steamID != 0 && access < EBotUserAccess.Master) || args.Length < 3 || !args[0].Equals("comment", StringComparison.OrdinalIgnoreCase)) {
   return null;
  }

  if (!ulong.TryParse(args[2], out ulong targetId)) {
   return "Неверный SteamID64!";
  }

  List<Bot> selectedBots;
  if (int.TryParse(args[1], out int count) && count > 0) {
   HashSet<Bot>? allBots = Bot.GetBots("ASF");
   if (allBots == null || allBots.Count == 0) {
    return "Нет доступных ботов!";
   }

   selectedBots = allBots
    .Where(b => b.IsConnectedAndLoggedOn)
    .OrderBy(_ => Rng.Next())
    .Take(count)
    .ToList();

   if (selectedBots.Count == 0) {
    return "Ни один бот сейчас не в сети!";
   }

   if (selectedBots.Count < count) {
    ASF.ArchiLogger.LogGenericWarning($"Запрошено {count} комментариев, но в сети только {selectedBots.Count} ботов.");
   }
  } else {
   HashSet<Bot>? bots = Bot.GetBots(args[1]);
   if (bots == null || bots.Count == 0) {
    return $"Бот {args[1]} не найден!";
   }

   selectedBots = bots.ToList();
  }

  string? customText = args.Length > 3 ? string.Join(" ", args.Skip(3)) : null;
  List<string> fileComments = File.Exists("comments.txt")
   ? File.ReadAllLines("comments.txt")
    .Where(l => !string.IsNullOrWhiteSpace(l))
    .OrderBy(_ => Rng.Next())
    .ToList()
   : new List<string>();

  if (string.IsNullOrWhiteSpace(customText) && fileComments.Count == 0) {
   return "Укажи текст в команде или создай файл comments.txt в папке ASF!";
  }

  List<string> results = new();
  int index = 0;

  foreach (Bot currentBot in selectedBots) {
   index++;
   if (!currentBot.IsConnectedAndLoggedOn) {
    results.Add($"[{currentBot.BotName}] Не в сети.");
    continue;
   }

   string textToSend = !string.IsNullOrWhiteSpace(customText)
    ? customText
    : fileComments[(index - 1) % fileComments.Count];

   string res = await PostCommentAsync(currentBot, targetId, textToSend);
   results.Add($"[{currentBot.BotName}] {res} (\"{textToSend}\")");

   if (index < selectedBots.Count) {
    int delaySec = Rng.Next(35, 56);
    ASF.ArchiLogger.LogGenericInfo($"Пауза {delaySec} сек. перед следующим ботом ({index}/{selectedBots.Count})...");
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

   using HttpClientHandler httpHandler = new() {
    CookieContainer = cookies,
    UseCookies = true,
    Proxy = proxy,
    UseProxy = proxy != null
   };

   using HttpClient client = new(httpHandler);
   client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");

   MethodInfo sendMethod = typeof(HttpClient).GetMethod("SendAsync", new[] { typeof(HttpRequestMessage) })!;

   using (HttpRequestMessage getReq = new(HttpMethod.Get, profileUri)) {
    Task<HttpResponseMessage> getTask = (Task<HttpResponseMessage>)sendMethod.Invoke(client, new object[] { getReq })!;
    using HttpResponseMessage getResp = await getTask.ConfigureAwait(false);
   }

   string? sessionId = cookies.GetCookies(communityUri)["sessionid"]?.Value;
   if (string.IsNullOrEmpty(sessionId)) {
    return "Не получен sessionid (проверь прокси или статус сессии).";
   }

   using FormUrlEncodedContent content = new(new Dictionary<string, string> {
    { "comment", text },
    { "count", "6" },
    { "sessionid", sessionId },
    { "feature2", "-1" }
   });

   using HttpRequestMessage postReq = new(HttpMethod.Post, postUri) { Content = content };
   postReq.Headers.Referrer = profileUri;

   Task<HttpResponseMessage> postTask = (Task<HttpResponseMessage>)sendMethod.Invoke(client, new object[] { postReq })!;
   using HttpResponseMessage postResp = await postTask.ConfigureAwait(false);

   string raw = await postResp.Content.ReadAsStringAsync().ConfigureAwait(false);

   return raw.Contains("\"success\":true", StringComparison.OrdinalIgnoreCase)
    ? "Успешно отправлен!"
    : $"Ответ Steam ({(int)postResp.StatusCode}): {raw}";
  } catch (Exception ex) {
   return $"Ошибка: {ex.InnerException?.Message ?? ex.Message}";
  }
 }
}
