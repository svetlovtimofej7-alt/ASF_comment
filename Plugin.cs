using System;
using System.Collections.Generic;
using System.Composition;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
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

   string res = await PostCommentAsync(currentBot, targetId, textToSend, cancellationToken);
   results.Add($"[{currentBot.BotName}] {res} (\"{textToSend}\")");

   if (index < bots.Count) {
    int delaySec = Rng.Next(35, 56);
    ASF.ArchiLogger.LogGenericInfo($"Пауза {delaySec} сек. перед следующим ботом...");
    await Task.Delay(delaySec * 1000, cancellationToken);
   }
  }

  return string.Join(Environment.NewLine, results);
 }

 private static async Task<string> PostCommentAsync(Bot bot, ulong targetId, string text, CancellationToken cancellationToken) {
  try {
   Uri communityUri = new("https://steamcommunity.com");
   Uri profileUri = new($"https://steamcommunity.com{targetId}");
   Uri postUri = new($"https://steamcommunity.com{targetId}/-1/");

   HttpClient http = bot.ArchiWebHandler.WebBrowser.HttpClient;

   using HttpRequestMessage getReq = new(HttpMethod.Get, profileUri);
   using HttpResponseMessage getRes = await http.SendAsync(getReq, cancellationToken);

   CookieCollection cookies = bot.ArchiWebHandler.WebBrowser.CookieContainer.GetCookies(communityUri);
   string? sessionId = cookies["sessionid"]?.Value;

   if (string.IsNullOrEmpty(sessionId)) {
    return $"Не получен sessionid (HTTP {(int)getRes.StatusCode}).";
   }

   using FormUrlEncodedContent content = new(new Dictionary<string, string> {
    { "comment", text },
    { "count", "6" },
    { "sessionid", sessionId },
    { "feature2", "-1" }
   });

   using HttpRequestMessage postReq = new(HttpMethod.Post, postUri) { Content = content };
   postReq.Headers.Referrer = profileUri;

   using HttpResponseMessage postRes = await http.SendAsync(postReq, cancellationToken);
   string raw = await postRes.Content.ReadAsStringAsync(cancellationToken);

   return raw.Contains("\"success\":true", StringComparison.OrdinalIgnoreCase)
    ? "Успешно отправлен!"
    : $"Ответ Steam ({(int)postRes.StatusCode}): {raw}";
  } catch (Exception ex) {
   return $"Ошибка: {ex.Message}";
  }
 }
}
