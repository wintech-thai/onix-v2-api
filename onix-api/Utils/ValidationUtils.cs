using System.Text.RegularExpressions;

namespace Its.Onix.Api.Utils
{
    public static class ValidationUtils
    {
        public static ValidationResult ValidatePassword(string password)
        {
            var result = new ValidationResult() { Status = "OK", Description = "" };

            var regex = new Regex(@"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[^a-zA-Z0-9]).{7,15}$");
            var ok = regex.IsMatch(password);

            if (!ok)
            {
                result.Status = "ERROR_VALIDATION_PASSWORD";
                result.Description = @"
1) Lenght of password must be between 7-15
2) Atleast 1 lower letter
3) Atleast 1 capital letter    
4) Atleast 1 special letter in this set {#, !, @, #}
";
            }

            return result;
        }

        public static ValidationResult ValidateKeyAndIV(string? keyIV)
        {
            var result = new ValidationResult() { Status = "OK", Description = "" };

            if (string.IsNullOrEmpty(keyIV))
            {
                result.Status = "ERROR_KEY_EMPTY";
                result.Description = "Key or input vector need to be 16 characters long";
                return result;
            }

            if (keyIV.Length < 16)
            {
                result.Status = "ERROR_KEY_TOO_SHORT";
                result.Description = "Key or input vector need to be 16 characters long";
                return result;
            }

            return result;
        }

        public static ValidationResult ValidateUserName(string userName)
        {
            var result = new ValidationResult() { Status = "OK", Description = "" };

            var regex = new Regex(@"^[a-zA-Z0-9._:-]{4,80}$");
            var ok = regex.IsMatch(userName);

            if (!ok)
            {
                result.Status = "ERROR_VALIDATION_USERNAME";
                result.Description = "User name must be in this regex format --> [a-zA-Z0-9._:-]{4,80}";
            }

            return result;
        }

        public static ValidationResult ValidateEmail(string email)
        {
            var result = new ValidationResult() { Status = "OK", Description = "" };

            var regex = new Regex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$");
            var ok = regex.IsMatch(email);

            if (!ok)
            {
                result.Status = "ERROR_VALIDATION_EMAIL";
                result.Description = "Incorrect email format";
            }

            return result;
        }

        public static ValidationResult ValidatePhone(string phone)
        {
            var result = new ValidationResult() { Status = "OK", Description = "" };

            // E.164 format: +<country><number>  (สูงสุด 15 digits)
            var regex = new Regex(@"^\+[1-9][0-9]{7,14}$");
            var ok = regex.IsMatch(phone ?? "");

            if (!ok)
            {
                result.Status = "ERROR_VALIDATION_PHONE";
                result.Description = "Incorrect phone format (must be E.164, e.g. +66812345678)";
            }

            return result;
        }

        public static ValidationResult ValidatePortalPageCode(string code)
        {
            var result = new ValidationResult() { Status = "OK", Description = "" };

            //ห้ามมีอักขระพิเศษ/space เพราะ code นี้จะถูกส่งไปเป็น query string ใน URL
            var regex = new Regex(@"^[a-zA-Z0-9_-]{1,50}$");
            var ok = regex.IsMatch(code ?? "");

            if (!ok)
            {
                result.Status = "ERROR_VALIDATION_PORTAL_PAGE_CODE";
                result.Description = "Portal page code must be in this regex format --> [a-zA-Z0-9_-]{1,50}, no spaces or special characters";
            }

            return result;
        }

        //ไม่ต้องเป๊ะมาก แค่กันไฟล์ขนาดใหญ่เกินไปและกันเคสที่ไม่ใช่ html เลยหลุดเข้ามา (เช่น paste เอกสาร word มาเฉยๆ)
        public static ValidationResult ValidatePortalPageThemeHtml(string html)
        {
            var result = new ValidationResult() { Status = "OK", Description = "" };

            const int maxLength = 200_000; //~200KB เผื่อ inline style/script พอสมควร

            if (string.IsNullOrWhiteSpace(html))
            {
                result.Status = "ERROR_VALIDATION_THEME_HTML";
                result.Description = "Html template is required";
                return result;
            }

            if (html.Length > maxLength)
            {
                result.Status = "ERROR_VALIDATION_THEME_HTML";
                result.Description = $"Html template is too large (max {maxLength:N0} characters)";
                return result;
            }

            if (!html.Contains('<') || !html.Contains('>'))
            {
                result.Status = "ERROR_VALIDATION_THEME_HTML";
                result.Description = "Html template does not look like valid html";
                return result;
            }

            return result;
        }

        //from/to เป็น "HH:mm" 24 ชั่วโมง, ไม่เช็คถ้า enabled != true
        public static ValidationResult ValidateTimeOfDayRange(bool? enabled, string? from, string? to)
        {
            var result = new ValidationResult() { Status = "OK", Description = "" };

            if (enabled != true)
            {
                return result;
            }

            var regex = new Regex(@"^([01]\d|2[0-3]):([0-5]\d)$");
            if (string.IsNullOrEmpty(from) || !regex.IsMatch(from) || string.IsNullOrEmpty(to) || !regex.IsMatch(to))
            {
                result.Status = "ERROR_VALIDATION_TIME_RANGE";
                result.Description = "Time must be in HH:mm (24-hour) format";
                return result;
            }

            if (string.CompareOrdinal(from, to) >= 0)
            {
                result.Status = "ERROR_VALIDATION_TIME_RANGE";
                result.Description = "'From' time must be earlier than 'To' time";
            }

            return result;
        }

        public static ValidationResult ValidationEffectiveDateInterval(DateTime? startDate, DateTime? endDate)
        {
            var result = new ValidationResult() { Status = "OK", Description = "" };

            if ((startDate != null) && (endDate != null))
            {
                if (startDate > endDate)
                {
                    result.Status = "ERROR_DATE_RANGE_INVALID";
                    result.Description = "End date must be greater than or equal start date!!!";
                }
            }

            return result;
        }
    }
}
