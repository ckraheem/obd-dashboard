using Android.App;
using Android.Content;
using Android.Media;
using AndroidX.Core.App;
using OdbDashboard.Graphics;

namespace OdbDashboard.App.Services;

public static partial class DriverAlerts
{
    const string ChannelId = "driver_alerts";
    const int NotificationId = 4711;

    static partial void PlatformNotify(DashboardAlert alert)
    {
        var context = Platform.AppContext;
        var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
        if (manager is null)
            return;
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && manager.GetNotificationChannel(ChannelId) is null)
        {
            var channel = new NotificationChannel(ChannelId, "Engine warnings", NotificationImportance.High)
            {
                Description = "Engine temperature over the limit you set. Sound, vibration and a pop-up on the phone and Android Auto."
            };
            channel.EnableVibration(true);
            channel.SetVibrationPattern([0, 400, 200, 400, 200, 400]);
            channel.SetSound(RingtoneManager.GetDefaultUri(RingtoneType.Notification),
                new AudioAttributes.Builder()
                    .SetUsage(AudioUsageKind.AssistanceNavigationGuidance)!
                    .SetContentType(AudioContentType.Sonification)!
                    .Build());
            manager.CreateNotificationChannel(channel);
        }

        var launch = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName!);
        var pending = launch is null ? null : PendingIntent.GetActivity(context, 1, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        var builder = new NotificationCompat.Builder(context, ChannelId)
            .SetContentTitle(alert.Title)!
            .SetContentText(alert.Detail)!
            .SetSmallIcon(Android.Resource.Drawable.StatSysWarning)!
            .SetPriority(NotificationCompat.PriorityHigh)!
            .SetCategory(NotificationCompat.CategoryAlarm)!
            .SetDefaults(NotificationCompat.DefaultAll)!
            .SetAutoCancel(true)!
            .SetContentIntent(pending)!;
        // Android Auto shows a car app's notification as a heads-up card when it carries this extender.
        builder.Extend(new AndroidX.Car.App.Notification.CarAppExtender.Builder()
            .SetContentTitle(alert.Title)!
            .SetContentText(alert.Detail)!
            .SetImportance((int)NotificationImportance.High)!
            .Build());
        manager.Notify(NotificationId, builder.Build());
    }
}
