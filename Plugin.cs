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
