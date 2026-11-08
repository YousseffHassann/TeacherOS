using TeacherOS.Application.Common;
using TeacherOS.Domain.Notifications;
using TeacherOS.Infrastructure.Notifications;
using Xunit;

namespace TeacherOS.UnitTests;

/// <summary>Every message leaving the app names its center next to the Muthabr mark.</summary>
public class MessageBrandingTests
{
    [Fact]
    public void CenterName_PrefersTheArabicName_AndFallsBackToEnglish()
    {
        Assert.Equal("سنتر النور", MessageBranding.CenterName("Al Nour Center", " سنتر النور "));
        Assert.Equal("Al Nour Center", MessageBranding.CenterName("Al Nour Center", "  "));
        Assert.Null(MessageBranding.CenterName(null, null));
    }

    [Fact]
    public void Signature_PutsTheCenterBeforeTheMuthabrMark()
    {
        Assert.Equal("سنتر النور | Muthabr | مثابر", MessageBranding.Signature("سنتر النور"));
        Assert.Equal("Muthabr | مثابر", MessageBranding.Signature(null));
    }

    [Fact]
    public void ChatText_OpensWithTheCenterAndMuthabr()
    {
        var notification = new Notification
        {
            TenantId = Guid.NewGuid(), Type = NotificationType.AbsenceAlert,
            Title = "تنبيه غياب", Message = "تم تسجيل غياب عمر."
        };

        Assert.Equal("🏫 سنتر النور | Muthabr | مثابر\n\n📢 تنبيه غياب\n\nتم تسجيل غياب عمر.",
            NotificationChatText.Compose(notification, "https://example.test", "سنتر النور"));
    }

    [Fact]
    public void PushBody_EndsWithTheCenterAndMuthabr()
    {
        var push = new WebPushMessage(Guid.NewGuid(), "AbsenceAlert", "t", "تنبيه غياب", "تم تسجيل غياب عمر.", "/inbox");

        using var json = System.Text.Json.JsonDocument.Parse(WebPushDelivery.BuildPayload(push, 1, "سنتر النور"));

        Assert.Equal("تم تسجيل غياب عمر.\n— سنتر النور | Muthabr | مثابر",
            json.RootElement.GetProperty("notification").GetProperty("body").GetString());
    }
}
