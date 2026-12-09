using Its.Onix.Api.Models;

namespace Its.Onix.Api.Utils
{
    //เช็ค allowed/blocked time window ของ user
    public static class LoginTimePolicyUtils
    {
        public static (bool Allowed, string? RejectReason) Check(MPortalRealmUser user)
        {
            if (user.AllowedTimeEnabled != true && user.BlockedTimeEnabled != true)
            {
                return (true, null);
            }

            TimeZoneInfo tz;
            try
            {
                tz = TimeZoneInfo.FindSystemTimeZoneById(user.LoginTimeZone ?? "UTC");
            }
            catch
            {
                tz = TimeZoneInfo.Utc;
            }

            var nowLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz).TimeOfDay;

            //เช็ค Allowed/Blocked แยกกันอิสระ
            if (user.AllowedTimeEnabled == true &&
                TimeSpan.TryParse(user.AllowedTimeFrom, out var allowedFrom) &&
                TimeSpan.TryParse(user.AllowedTimeTo, out var allowedTo))
            {
                if (nowLocal < allowedFrom || nowLocal > allowedTo)
                {
                    return (false, "OUTSIDE_ALLOWED_LOGIN_TIME - current time is outside the allowed login window");
                }
            }

            if (user.BlockedTimeEnabled == true &&
                TimeSpan.TryParse(user.BlockedTimeFrom, out var blockedFrom) &&
                TimeSpan.TryParse(user.BlockedTimeTo, out var blockedTo))
            {
                if (nowLocal >= blockedFrom && nowLocal <= blockedTo)
                {
                    return (false, "WITHIN_BLOCKED_LOGIN_TIME - current time is within the blocked login window");
                }
            }

            return (true, null);
        }
    }
}
