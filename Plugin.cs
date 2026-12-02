using System;
using System.Collections.Generic;
using System.Composition;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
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
   Uri profileUri = new UriBuilder("https", "steamcommunity.com", 443, $"profiles/{targetId}/").Uri;
   Uri postUri = new UriBuilder("https", "steamcommunity.com", 443, $"comment/Profile/post/{targetId}/-1/").Uri;

   Dictionary<string, string> data = new() {
    { "comment", text },
    { "count", "6" },
    { "feature2", "-1" }
   };

   PropertyInfo? prop = bot.GetType().GetProperty("ArchiWebHandler", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
   object? handler = prop?.GetValue(bot);
   if (handler == null) {
    return "ArchiWebHandler не найден.";
   }

   MethodInfo? method = handler.GetType()
    .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
    .FirstOrDefault(m => m.Name == "UrlPostToJsonObjectWithSession" && m.IsGenericMethodDefinition);

   if (method == null) {
    return "Метод UrlPostToJsonObjectWithSession не найден.";
   }

   MethodInfo genericMethod = method.MakeGenericMethod(typeof(JsonElement));
   ParameterInfo[] pars = genericMethod.GetParameters();
   object?[] invokeArgs = new object?[pars.Length];
   invokeArgs[0] = postUri;

   for (int i = 1; i < pars.Length; i++) {
    if (pars[i].Name == "data") {
     invokeArgs[i] = data;
    } else if (pars[i].Name == "referer") {
     invokeArgs[i] = profileUri;
    } else {
     invokeArgs[i] = pars[i].HasDefaultValue ? pars[i].DefaultValue : null;
    }
   }

   Task task = (Task)genericMethod.Invoke(handler, invokeArgs)!;
   await task.ConfigureAwait(false);

   object? response = task.GetType().GetProperty("Result")?.GetValue(task);
   if (response == null) {
    return "Steam не ответил (проверь прокси или статус аккаунта).";
   }

   object? content = response.GetType().GetProperty("Content")?.GetValue(response);
   string raw = content?.ToString() ?? "";

   return raw.Contains("\"success\":true", StringComparison.OrdinalIgnoreCase)
    ? "Успешно отправлен!"
    : $"Ответ Steam: {raw}";
  } catch (Exception ex) {
   return $"Ошибка: {ex.InnerException?.Message ?? ex.Message}";
  }
 }
}
