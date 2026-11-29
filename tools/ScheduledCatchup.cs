using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;

internal static class ScheduledCatchup
{
    private static readonly string DirectoryPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config");
    private static readonly string Setting = Path.Combine(DirectoryPath, "scheduled-catchup.txt");
    private static int posted;
    private static DateTime nextDispatch;

    private static object Get(object source, string name)
    {
        return source.GetType().GetProperty(name).GetValue(source, null);
    }

    private static object Instance(Assembly assembly, string type)
    {
        return assembly.GetType(type, true).GetProperty("Instance").GetValue(null, null);
    }

    internal static void Run()
    {
        while (true)
        {
            try
            {
                if (File.Exists(Setting) && Interlocked.CompareExchange(ref posted, 1, 0) == 0)
                {
                    bool queued = false;
                    try
                    {
                        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                        {
                            var instances = assembly.GetType("MFAAvalonia.Helper.Instances");
                            if (instances == null || StartupHook.GetReadyModel(instances, assembly) == null)
                                continue;
                            var dispatcher = assembly.GetType("MFAAvalonia.Helper.DispatcherHelper", true);
                            var post = dispatcher.GetMethod("PostOnMainThread");
                            Action tick = () =>
                            {
                                try { Check(assembly, DateTime.Now); }
                                catch (Exception error) { System.Diagnostics.Trace.WriteLine(error); }
                                finally { Interlocked.Exchange(ref posted, 0); }
                            };
                            post.Invoke(null, new object[] { tick, Activator.CreateInstance(post.GetParameters()[1].ParameterType) });
                            queued = true;
                            break;
                        }
                    }
                    finally
                    {
                        if (!queued) Interlocked.Exchange(ref posted, 0);
                    }
                }
            }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine(error); }
            Thread.Sleep(5000);
        }
    }

    internal static bool IsMissed(DateTime scheduled, DateTime enabledAt, DateTime now)
    {
        return scheduled.Date == now.Date && scheduled >= enabledAt && scheduled.AddMinutes(1) <= now;
    }

    private static void Check(Assembly assembly, DateTime now)
    {
        DateTime enabledAt;
        if (!File.Exists(Setting) || !DateTime.TryParseExact(File.ReadAllText(Setting).Trim(), "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out enabledAt))
            return;

        var timerModel = Instance(assembly, "MFAAvalonia.ViewModels.Other.TimerModel");
        var timers = (IEnumerable)Get(timerModel, "Timers");
        var stateFile = Path.Combine(DirectoryPath, "scheduled-catchup-" + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");
        var handled = new HashSet<string>(File.Exists(stateFile) ? File.ReadAllLines(stateFile) : new string[0]);
        var pending = new List<Tuple<DateTime, int, string, object>>();
        bool nativeTimerDue = false;
        bool customConfig = (bool)Get(timerModel, "CustomConfig");
        var manager = Instance(assembly, "MFAAvalonia.Extensions.MaaFW.MaaProcessorManager");
        var getViewModel = manager.GetType().GetMethod("GetViewModel");
        var ids = new List<string>();
        foreach (object entry in (IEnumerable)manager.GetType().GetMethod("GetAllInstanceIdsAndNames").Invoke(manager, null))
            ids.Add((string)entry.GetType().GetField("Item1").GetValue(entry));
        foreach (object timer in timers)
        {
            if (!(bool)Get(timer, "IsOn")) continue;
            var scheduled = now.Date.Add((TimeSpan)Get(timer, "Time"));
            var scheduleProperty = timer.GetType().GetProperty("ScheduleConfig");
            if (scheduleProperty != null)
            {
                var schedule = scheduleProperty.GetValue(timer, null);
                if (!(bool)schedule.GetType().GetMethod("ShouldTrigger").Invoke(schedule, new object[] { scheduled })) continue;
            }
            nativeTimerDue |= scheduled <= now && now < scheduled.AddMinutes(1);
            var action = timer.GetType().GetProperty("TimerAction");
            if (action != null && action.GetValue(timer, null).ToString() != "StartTask") continue;
            int id = (int)Get(timer, "TimerId");
            string target = (string)Get(timer, "TimerConfig");
            // With multiple profiles the ordinary timer needs explicit binding;
            // a missed occurrence has no trustworthy previously active profile.
            if (!customConfig) target = ids.Count == 1 ? ids[0] : null;
            if (string.IsNullOrEmpty(target) || !ids.Contains(target)) continue;
            string key = scheduled.ToString("HH:mm", CultureInfo.InvariantCulture) + "\t" + id + "\t" + target;
            if (handled.Contains(key)) continue;
            var last = Get(timer, "LastTriggered") as DateTime?;
            if (last.HasValue && last.Value >= scheduled && last.Value < scheduled.AddMinutes(1))
            {
                File.AppendAllText(stateFile, key + Environment.NewLine);
                continue;
            }
            if (IsMissed(scheduled, enabledAt, now)) pending.Add(Tuple.Create(scheduled, id, key, timer));
        }
        if (nativeTimerDue || pending.Count == 0 || now < nextDispatch) return;

        foreach (var id in ids)
        {
            var model = getViewModel.Invoke(manager, new object[] { id });
            if (model != null && (bool)Get(model, "IsRunning")) return;
        }
        pending.Sort((a, b) => a.Item1 == b.Item1 ? a.Item2.CompareTo(b.Item2) : a.Item1.CompareTo(b.Item1));
        var next = pending[0];
        var trigger = timerModel.GetType().GetMethod("TriggerFromPlatform");
        var legacy = timerModel.GetType().GetMethod("ExecuteTimerTask", BindingFlags.Instance | BindingFlags.NonPublic);
        if (trigger == null && (legacy == null || legacy.GetParameters().Length != 1 ||
            !legacy.GetParameters()[0].ParameterType.IsInstanceOfType(next.Item4))) return;
        // Record before dispatch so a shutdown or uncertain start cannot replay it.
        File.AppendAllText(stateFile, next.Item3 + Environment.NewLine);
        nextDispatch = now.AddSeconds(20);
        if (trigger != null)
            trigger.Invoke(timerModel, new object[] { next.Item2, new DateTimeOffset(next.Item1).ToUnixTimeMilliseconds() });
        else
            legacy.Invoke(timerModel, new object[] { next.Item4 });
    }
}
