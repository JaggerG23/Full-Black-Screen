using System;
using System.Collections.Generic;
using System.Globalization;

namespace MonitorBlackout
{
    public enum OverrideMode
    {
        None,
        ForceOn,
        ForceOff
    }

    public sealed class ScheduleEvaluation
    {
        public bool ShouldBeBlackout { get; set; }
        public bool ScheduledActive { get; set; }
        public bool StateChanged { get; set; }
        public OverrideMode ActiveOverride { get; set; }

        public ScheduleEvaluation()
        {
            ShouldBeBlackout = false;
            ScheduledActive = false;
            StateChanged = false;
            ActiveOverride = OverrideMode.None;
        }
    }

    public sealed class ScheduleEngine
    {
        private OverrideMode _overrideMode;
        private bool _currentBlackoutState;
        private bool? _lastScheduledActive;

        public OverrideMode CurrentOverride
        {
            get { return _overrideMode; }
        }

        public bool CurrentBlackoutState
        {
            get { return _currentBlackoutState; }
        }

        public ScheduleEngine()
        {
            _overrideMode = OverrideMode.None;
            _currentBlackoutState = false;
            _lastScheduledActive = null;
        }

        public static bool IsWithinSchedule(AppConfig config, DateTime localNow)
        {
            if (config == null || !config.ScheduleEnabled || config.ActiveDays == null || config.ActiveDays.Length < 7)
            {
                return false;
            }

            TimeSpan trigger = new TimeSpan(ClampInt(config.TriggerHour, 0, 23), ClampInt(config.TriggerMinute, 0, 59), 0);
            TimeSpan disable = new TimeSpan(ClampInt(config.DisableHour, 0, 23), ClampInt(config.DisableMinute, 0, 59), 0);

            if (trigger == disable)
            {
                return false;
            }

            TimeSpan tod = localNow.TimeOfDay;
            int today = (int)localNow.DayOfWeek;

            if (trigger < disable)
            {
                return config.ActiveDays[today] && tod >= trigger && tod < disable;
            }

            int yesterday = (today + 6) % 7;
            bool afterTriggerToday = tod >= trigger && config.ActiveDays[today];
            bool beforeDisableFromYesterday = tod < disable && config.ActiveDays[yesterday];
            return afterTriggerToday || beforeDisableFromYesterday;
        }

        public ScheduleEvaluation Evaluate(DateTime localNow, AppConfig config)
        {
            bool scheduledActive = IsWithinSchedule(config, localNow);
            bool previousState = _currentBlackoutState;

            if (_lastScheduledActive.HasValue && _lastScheduledActive.Value != scheduledActive)
            {
                _overrideMode = OverrideMode.None;
                _currentBlackoutState = scheduledActive;
            }
            else
            {
                if (_overrideMode == OverrideMode.ForceOn)
                {
                    _currentBlackoutState = true;
                }
                else if (_overrideMode == OverrideMode.ForceOff)
                {
                    _currentBlackoutState = false;
                }
                else
                {
                    _currentBlackoutState = scheduledActive;
                }
            }

            _lastScheduledActive = scheduledActive;

            ScheduleEvaluation result = new ScheduleEvaluation();
            result.ShouldBeBlackout = _currentBlackoutState;
            result.ScheduledActive = scheduledActive;
            result.StateChanged = (_currentBlackoutState != previousState);
            result.ActiveOverride = _overrideMode;
            return result;
        }

        public void SetManualBlackout(bool on, DateTime localNow, AppConfig config)
        {
            bool scheduledActive = IsWithinSchedule(config, localNow);
            _lastScheduledActive = scheduledActive;
            _currentBlackoutState = on;

            if (on == scheduledActive)
            {
                _overrideMode = OverrideMode.None;
            }
            else
            {
                _overrideMode = on ? OverrideMode.ForceOn : OverrideMode.ForceOff;
            }
        }

        public void ClearOverride()
        {
            _overrideMode = OverrideMode.None;
        }

        public void ResetTracking()
        {
            _lastScheduledActive = null;
        }

        public static string GetScheduleSummary(AppConfig config)
        {
            if (config == null || !config.ScheduleEnabled)
            {
                return "Schedule disabled";
            }

            int tHour = ClampInt(config.TriggerHour, 0, 23);
            int tMin = ClampInt(config.TriggerMinute, 0, 59);
            int dHour = ClampInt(config.DisableHour, 0, 23);
            int dMin = ClampInt(config.DisableMinute, 0, 59);

            if (tHour == dHour && tMin == dMin)
            {
                return "Schedule inactive (trigger and restore times match)";
            }

            bool overnight = (tHour * 60 + tMin) > (dHour * 60 + dMin);
            string daysLabel = FormatDaysSummary(config.ActiveDays);
            string rangeLabel = string.Format(
                CultureInfo.InvariantCulture,
                "{0:00}:{1:00} to {2:00}:{3:00}",
                tHour,
                tMin,
                dHour,
                dMin);

            if (overnight)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0} (overnight) - {1}", rangeLabel, daysLabel);
            }

            return string.Format(CultureInfo.InvariantCulture, "{0} - {1}", rangeLabel, daysLabel);
        }

        public static string GetNextTransitionText(AppConfig config, DateTime localNow)
        {
            if (config == null || !config.ScheduleEnabled)
            {
                return "Next transition: None (schedule disabled)";
            }

            int tHour = ClampInt(config.TriggerHour, 0, 23);
            int tMin = ClampInt(config.TriggerMinute, 0, 59);
            int dHour = ClampInt(config.DisableHour, 0, 23);
            int dMin = ClampInt(config.DisableMinute, 0, 59);

            if (tHour == dHour && tMin == dMin)
            {
                return "Next transition: None (trigger and restore times match)";
            }

            bool anyDayEnabled = false;
            if (config.ActiveDays != null && config.ActiveDays.Length >= 7)
            {
                for (int i = 0; i < 7; i++)
                {
                    if (config.ActiveDays[i])
                    {
                        anyDayEnabled = true;
                        break;
                    }
                }
            }

            if (!anyDayEnabled)
            {
                return "Next transition: None (no active days selected)";
            }

            TimeSpan trigger = new TimeSpan(tHour, tMin, 0);
            TimeSpan disable = new TimeSpan(dHour, dMin, 0);
            bool currentScheduled = IsWithinSchedule(config, localNow);

            List<DateTime> candidates = new List<DateTime>();
            DateTime startDate = localNow.Date;
            for (int dayOffset = 0; dayOffset <= 8; dayOffset++)
            {
                DateTime day = startDate.AddDays(dayOffset);
                DateTime triggerPoint = day.Add(trigger);
                DateTime disablePoint = day.Add(disable);

                if (triggerPoint > localNow)
                {
                    candidates.Add(triggerPoint);
                }

                if (disablePoint > localNow)
                {
                    candidates.Add(disablePoint);
                }
            }

            candidates.Sort();

            for (int i = 0; i < candidates.Count; i++)
            {
                DateTime candidate = candidates[i];
                bool stateAtCandidate = IsWithinSchedule(config, candidate);
                if (stateAtCandidate != currentScheduled)
                {
                    string action = stateAtCandidate ? "Blackout" : "Restore";
                    string dayText = FormatRelativeDay(localNow.Date, candidate.Date);
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "Next: {0} {1} at {2:00}:{3:00}",
                        action,
                        dayText,
                        candidate.Hour,
                        candidate.Minute);
                }
            }

            return "Next transition: None";
        }

        private static string FormatRelativeDay(DateTime today, DateTime target)
        {
            if (target == today)
            {
                return "today";
            }

            if (target == today.AddDays(1))
            {
                return "tomorrow";
            }

            return target.ToString("ddd", CultureInfo.InvariantCulture);
        }

        private static string FormatDaysSummary(bool[] activeDays)
        {
            if (activeDays == null || activeDays.Length < 7)
            {
                return "Every day";
            }

            int count = 0;
            for (int i = 0; i < 7; i++)
            {
                if (activeDays[i])
                {
                    count++;
                }
            }

            if (count == 7)
            {
                return "Every day";
            }

            if (count == 0)
            {
                return "No days selected";
            }

            bool weekdaysOnly = !activeDays[0] && activeDays[1] && activeDays[2] && activeDays[3] && activeDays[4] && activeDays[5] && !activeDays[6];
            if (weekdaysOnly)
            {
                return "Weekdays";
            }

            bool weekendsOnly = activeDays[0] && !activeDays[1] && !activeDays[2] && !activeDays[3] && !activeDays[4] && !activeDays[5] && activeDays[6];
            if (weekendsOnly)
            {
                return "Weekends";
            }

            string[] shortNames = new string[] { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
            List<string> enabledNames = new List<string>();
            for (int i = 0; i < 7; i++)
            {
                if (activeDays[i])
                {
                    enabledNames.Add(shortNames[i]);
                }
            }

            return string.Join(", ", enabledNames.ToArray());
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }

            if (value > max)
            {
                return max;
            }

            return value;
        }
    }
}
