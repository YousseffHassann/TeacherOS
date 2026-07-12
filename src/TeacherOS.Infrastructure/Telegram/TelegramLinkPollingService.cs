using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.Infrastructure.Telegram;

/// <summary>
/// Long-polls the bot for <c>/start &lt;code&gt;</c> messages and links the sending
/// chat to the account that generated the code. Polling (not a webhook) because
/// self-hosted deployments rarely have a public HTTPS endpoint.
/// </summary>
public sealed class TelegramLinkPollingService(
    TelegramBotClient bot,
    IServiceScopeFactory scopeFactory,
    ILogger<TelegramLinkPollingService> logger) : BackgroundService
{
    private const string Help =
        "To link your TeacherOS account, open Account settings in the app and tap " +
        "\"Link Telegram\" — it opens this chat with your one-time code.\n" +
        "لربط حسابك في TeacherOS افتح إعدادات الحساب في التطبيق واضغط \"ربط تيليجرام\".";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!bot.IsConfigured)
        {
            logger.LogInformation("Telegram bot token not configured — link polling disabled");
            return;
        }

        logger.LogInformation("Telegram link polling started");
        long offset = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var updates = await bot.GetUpdatesAsync(offset, timeoutSeconds: 25, stoppingToken);
                foreach (var update in updates)
                {
                    offset = Math.Max(offset, update.UpdateId + 1);
                    if (update.ChatId != 0 && !string.IsNullOrWhiteSpace(update.Text))
                        await HandleMessageAsync(update.ChatId, update.Text.Trim(), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Telegram polling iteration failed; retrying in 10s");
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
        }
    }

    private async Task HandleMessageAsync(long chatId, string text, CancellationToken ct)
    {
        if (!text.StartsWith("/start", StringComparison.OrdinalIgnoreCase))
        {
            await bot.SendAsync(chatId, Help, ct);
            return;
        }

        var code = text["/start".Length..].Trim();
        if (code.Length == 0)
        {
            await bot.SendAsync(chatId, Help, ct);
            return;
        }

        // No ambient tenant/user here — resolve the account by code across tenants.
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.TelegramLinkCode == code && !u.IsDeleted, ct);

        if (user is null || user.TelegramLinkCodeExpiresAtUtc is not { } expires
            || DateTime.UtcNow >= expires)
        {
            await bot.SendAsync(chatId,
                "This link code is invalid or has expired. Generate a new one from Account settings.\n" +
                "هذا الرمز غير صالح أو منتهي الصلاحية. أنشئ رمزًا جديدًا من إعدادات الحساب.", ct);
            return;
        }

        user.TelegramChatId = chatId;
        user.TelegramLinkCode = null;
        user.TelegramLinkCodeExpiresAtUtc = null;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Telegram chat linked for user {UserId}", user.Id);

        await bot.SendAsync(chatId,
            $"✅ Linked to TeacherOS ({user.Email}). Notifications will arrive here.\n" +
            "تم الربط بحساب TeacherOS بنجاح. ستصلك الإشعارات هنا.", ct);
    }
}
