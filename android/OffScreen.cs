// Framenal for Android: what happens while you're in another app. A command keeps running (a small "running" notification
// keeps Android from freezing the app), and a long one tells you when it's done.
using System;
using System.IO;
using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace Framenal
{
    static class OffScreen
    {
        const string Channel = "commands";
        const int RunningId = 1, FinishedId = 2;
        public static Activity Activity;   // set while the app is open
        public static bool Away;            // true while another app is in front
        public static string Running;       // the command running now, or null
        public static Action Resumed;       // the app is back on screen
        static bool serviceOn;

        static Context Ctx { get { return Application.Context; } }

        static void MakeChannel()
        {
            if (Build.VERSION.SdkInt < BuildVersionCodes.O) return;
            var nm = (NotificationManager)Ctx.GetSystemService(Context.NotificationService);
            nm.CreateNotificationChannel(new NotificationChannel(Channel, "Commands", NotificationImportance.Default)
                { Description = "When a command on the headset finishes" });
        }

        // Asks once (Android 13 and later) to show notifications. Saying no just means no "finished" notifications.
        public static void AskOnce(string dataDir)
        {
            string marker = Path.Combine(dataDir, "asked-notifications");
            if (Build.VERSION.SdkInt < BuildVersionCodes.Tiramisu || Activity == null || File.Exists(marker)) return;
            try { File.WriteAllText(marker, ""); } catch { }
            if (Activity.CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
                Activity.RequestPermissions(new[] { Manifest.Permission.PostNotifications }, 1);
        }

        static Notification.Builder Builder()
        {
            var b = Build.VERSION.SdkInt >= BuildVersionCodes.O ? new Notification.Builder(Ctx, Channel) : new Notification.Builder(Ctx);
            var open = Ctx.PackageManager.GetLaunchIntentForPackage(Ctx.PackageName);
            open.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ReorderToFront);
            b.SetSmallIcon(Resource.Drawable.icon)
             .SetContentIntent(PendingIntent.GetActivity(Ctx, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent));
            return b;
        }

        // Called as the app leaves the screen with a command still running.
        public static void KeepRunning(string command)
        {
            if (serviceOn) return;
            MakeChannel();
            RunningService.Text = command;
            try
            {
                var i = new Intent(Ctx, typeof(RunningService));
                if (Build.VERSION.SdkInt >= BuildVersionCodes.O) Ctx.StartForegroundService(i); else Ctx.StartService(i);
                serviceOn = true;
            }
            catch { } // not allowed right now: the command still runs as long as Android lets the app be
        }

        public static void StopKeepingRunning()
        {
            if (!serviceOn) return;
            serviceOn = false;
            try { Ctx.StopService(new Intent(Ctx, typeof(RunningService))); } catch { }
        }

        public static void Finished(string title, string command)
        {
            MakeChannel();
            var nm = (NotificationManager)Ctx.GetSystemService(Context.NotificationService);
            try { nm.Notify(FinishedId, Builder().SetContentTitle(title).SetContentText(command).SetAutoCancel(true).Build()); }
            catch { } // notifications turned off
        }

        [Service(Exported = false, ForegroundServiceType = ForegroundService.TypeDataSync)]
        public class RunningService : Service
        {
            public static string Text = "";

            public override IBinder OnBind(Intent intent) { return null; }

            public override StartCommandResult OnStartCommand(Intent intent, StartCommandFlags flags, int startId)
            {
                var n = Builder().SetContentTitle("Running on the headset").SetContentText(Text).SetOngoing(true).Build();
                if (Build.VERSION.SdkInt >= BuildVersionCodes.Q) StartForeground(RunningId, n, ForegroundService.TypeDataSync);
                else StartForeground(RunningId, n);
                return StartCommandResult.NotSticky;
            }
        }
    }
}
