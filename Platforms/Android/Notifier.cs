using Android.App;
using Android.Content;
using Android.OS;
using SMSForwarder.Services;

namespace SMSForwarder.Platforms.Android
{
    /// <summary>
    /// Publica una notificacion local cuando llega un SMS nuevo. Canal, titulo, ids y errores se
    /// deciden en <see cref="IncomingNotice"/>; aqui solo quedan las llamadas a Android.
    /// </summary>
    public static class Notifier
    {
        public static void NotifyIncoming(Context context, string sender, string body) =>
            IncomingNotice.Show(() => Port.Open(context), sender, body);

        private sealed class Port(Context context, NotificationManager nm) : INotificationPort
        {
            public static INotificationPort? Open(Context context) =>
                context.GetSystemService(Context.NotificationService) is NotificationManager nm ? new Port(context, nm) : null;

            public void EnsureChannel(string id, string name, string description)
            {
                if (Build.VERSION.SdkInt >= BuildVersionCodes.O && nm.GetNotificationChannel(id) == null)
                    nm.CreateNotificationChannel(new NotificationChannel(id, name, NotificationImportance.High) { Description = description });
            }

            public void Post(int id, string channelId, string title, string body)
            {
                var launch = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName!);
                launch?.AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
                var pi = launch == null ? null : PendingIntent.GetActivity(context, 0, launch, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

#pragma warning disable CS0618
                var b = Build.VERSION.SdkInt >= BuildVersionCodes.O ? new Notification.Builder(context, channelId) : new Notification.Builder(context);
#pragma warning restore CS0618
                b.SetContentTitle(title)
                 .SetContentText(body)
                 .SetSmallIcon(context.ApplicationInfo!.Icon)
                 .SetAutoCancel(true)
                 .SetStyle(new Notification.BigTextStyle().BigText(body));
                if (pi != null) b.SetContentIntent(pi);

                nm.Notify(id, b.Build());
            }
        }
    }
}
