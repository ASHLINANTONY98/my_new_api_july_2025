using AppSuiteMVC.Models.MenuModel;
using AppSuiteMVC.Repository;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.CSharp.RuntimeBinder;
using Newtonsoft.Json.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace AppSuiteMVC.Controllers
{
    public class EmpProfileController : Controller
    {
        private readonly ILogger<EmpProfileController> _logger;
        private readonly DecryptionRepo _repo;
        private readonly GetDataRepo _Grepo;
        private readonly PostDataRepo _Prepo;
        private readonly string baseurl;
        private readonly string rootfolder;
        private readonly int OTPacc_id;
        private readonly IConfiguration _configuration;

        public string MainHeadID = "1";

        private const string SessionUserKey = "UserId";

        // every call goes to proc_mod_hrms_get with p_flag = EMP_PROFILE_MVC and
        // p_pageval = <inner flag> + Sep + <inner indata>   (e.g. "70|123~4567")
        private const string ProcFlag = "EMP_PROFILE_MVC";
        private const string Sep = "|";

        // inner proc flags used directly by this controller
        private const string FlagAccess = "29";
        private const string FlagPersonal = "70";
        private const string AccessSuffix = "µ3µ65";
        private const char ApiSep = '^';
        private const string TokenExpiredText = "Token has expired";

        // report kinds; their flags can only be called through GetReportData (with the signed link), never through getAPIData
        private const string KindCust = "cust";
        private static readonly Dictionary<string, string[]> KindFlags = new()
        {
            ["leave"] = new[] { "151", "152" },
            ["auth"] = new[] { "101" },
            ["short"] = new[] { "100" },
            [KindCust] = new[] { "98", "99" }
        };
        private static readonly Dictionary<string, string> KindAction = new()
        {
            ["leave"] = "Leave_Report",
            ["auth"] = "Penalty_Authorized",
            ["short"] = "Penalty_Short",
            [KindCust] = "Cust_Complaints"
        };

        // signed link token = kind|emp|from|to|userId   (encrypted, tamper-proof and time-limited by Data Protection)
        private const char TokenSep = '|';
        private const int TokenKind = 0;
        private const int TokenEmp = 1;
        private const int TokenFrom = 2;
        private const int TokenTo = 3;
        private const int TokenUser = 4;
        private const int TokenParts = 5;
        private const int RangeParts = 2;
        private static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(30);
        private readonly ITimeLimitedDataProtector _protector;

        private sealed record LinkData(string Kind, string Emp, string From, string To);

        private static readonly Regex EmpRx = new(@"^[0-9]{1,6}$", RegexOptions.None, TimeSpan.FromSeconds(1));
        private static readonly Regex DateRx = new(@"^[0-9]{2}-[A-Za-z]{3}-[0-9]{4}$", RegexOptions.None, TimeSpan.FromSeconds(1));

        public EmpProfileController(
            ILogger<EmpProfileController> logger,
            DecryptionRepo repo, GetDataRepo grepo,
            PostDataRepo Prepo,
            IConfiguration configuration,
            IDataProtectionProvider dataProtection)
        {
            _protector = dataProtection.CreateProtector("EmpProfile.ReportLink.v1").ToTimeLimitedDataProtector();
            _logger = logger;
            _repo = repo;
            _Grepo = grepo;
            _Prepo = Prepo;
            _configuration = configuration;
            baseurl = _configuration.GetValue<string>("BasValues:BaseUrl") ?? "";
            rootfolder = _configuration.GetValue<string>("BasValues:root") ?? "";
            OTPacc_id = _configuration.GetValue("BasValues:otp_acc_id", 0);
        }

        public IActionResult Index() => View();

        // ---------------- main page ----------------
        public IActionResult Emp_Profile_View(string datas)
        {
            ViewData["HeadName"] = datas;
            return View(BuildCommon());
        }

        // ---------------- the 4 report pages (opened from the View buttons) ----------------
        // t = signed + encrypted token made by ReportLink; the browser cannot edit the employee or dates inside it
        public IActionResult Leave_Report(string t) => ReportPage("leave", "LEAVE REPORT", t);

        public IActionResult Penalty_Authorized(string t) =>
            ReportPage("auth", "AUTHORIZED SIGNATORY PENALTY REPORT", t);

        public IActionResult Penalty_Short(string t) =>
            ReportPage("short", "EMPLOYEE SHORTLY PENALTY REPORT", t);

        public IActionResult Cust_Complaints(string t) =>
            ReportPage(KindCust, "CUSTOMER COMPLAINTS RESOLUTION DETAILS", t);

        // the main page asks for a link when a View button is clicked
        public IActionResult ReportLink(string kind, string emp, string range)
        {
            var userId = CurrentUser();
            if (userId.Length == 0)
            {
                return Unauthorized();
            }

            if (!TryParseLinkRequest(kind, emp, range, out var link))
            {
                return BadRequest();
            }

            if (!IsEmpAuthorized(link.Emp, userId))
            {
                return StatusCode(StatusCodes.Status403Forbidden);
            }

            var payload = string.Join(TokenSep, link.Kind, link.Emp, link.From, link.To, userId);
            var token = _protector.Protect(payload, LinkLifetime);
            return Content(Url.Action(KindAction[link.Kind], "EmpProfile", new { t = token }) ?? "");
        }

        private static bool TryParseLinkRequest(string kind, string emp, string range, out LinkData link)
        {
            link = new LinkData("", "", "", "");
            if (string.IsNullOrEmpty(kind) || !KindFlags.ContainsKey(kind) || !EmpRx.IsMatch(emp ?? ""))
            {
                return false;
            }

            if (kind == KindCust)
            {
                link = new LinkData(kind, emp, "", "");
                return true;
            }

            var parts = (range ?? "").Split('~');
            if (parts.Length != RangeParts || !DateRx.IsMatch(parts[0]) || !DateRx.IsMatch(parts[1]))
            {
                return false;
            }

            link = new LinkData(kind, emp, parts[0], parts[1]);
            return true;
        }

        private IActionResult ReportPage(string rpt, string title, string t)
        {
            var userId = CurrentUser();
            if (userId.Length == 0)
            {
                return RedirectToAction("Dashboard", "Home");
            }

            if (!TryReadLink(t, userId, out var d) || d.Kind != rpt)
            {
                return BadRequest("This link is invalid or has expired. Please open the report again from the Employee Profile page.");
            }

            var model = BuildCommon();
            ViewData["rpt"] = rpt;
            ViewData["RptTitle"] = title;
            ViewData["RptToken"] = t;
            ViewData["RptFrom"] = d.From;   // shown in the heading only
            ViewData["RptTo"] = d.To;
            ViewData["RptAllowed"] = IsEmpAuthorized(d.Emp, userId);
            return View("Emp_Report", model);
        }

        // ---------------- data (called by the views through JS) ----------------
        public string getAPIData(string datas)
        {
            var parts = (datas ?? "").Split(ApiSep);
            if (parts.Length < 2 || IsReportFlag(parts[0]))
            {
                return null;   // report data only through GetReportData
            }

            var userId = CurrentUser();
            if (userId.Length == 0)
            {
                return null;
            }

            var indata = BuildApiInput(parts[0], parts[1], userId);
            return indata == null ? null : TryCallProc(parts[0], indata);
        }

        // report data: employee and dates come from the signed token, never from the browser
        public string GetReportData(string t, string flag)
        {
            var userId = CurrentUser();
            if (userId.Length == 0 || !TryReadLink(t, userId, out var d))
            {
                return null;
            }

            if (!KindFlags[d.Kind].Contains(flag) || !IsEmpAuthorized(d.Emp, userId))
            {
                return null;
            }

            var indata = d.Kind == KindCust ? d.Emp : d.Emp + "~" + d.From + "~" + d.To;
            return TryCallProc(flag, indata);
        }

        // ---------------- helpers ----------------
        private string CurrentUser() => HttpContext.Session.GetString(SessionUserKey) ?? "";

        private static bool IsReportFlag(string flag) => KindFlags.Values.Any(v => v.Contains(flag));

        // the logged-in user always comes from the session, never from the browser
        private static string BuildApiInput(string flag, string indata, string userId)
        {
            if (flag == FlagAccess)
            {
                return userId + AccessSuffix;
            }

            var empId = indata.Split('~')[0];
            if (!EmpRx.IsMatch(empId))
            {
                return null;
            }

            return flag == FlagPersonal ? empId + "~" + userId : indata;
        }

        private bool TryReadLink(string t, string userId, out LinkData data)
        {
            data = new LinkData("", "", "", "");
            try
            {
                var p = _protector.Unprotect(t ?? "").Split(TokenSep);
                if (p.Length != TokenParts || !KindFlags.ContainsKey(p[TokenKind]) || p[TokenUser] != userId)
                {
                    return false;
                }

                data = new LinkData(p[TokenKind], p[TokenEmp], p[TokenFrom], p[TokenTo]);
                return true;
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                return false;   // edited, expired or not ours
            }
        }

        private string ApiPath() => baseurl + "hrmsmoduleapi/api/HRMSModuleAPI/GetDataHRMS/";

        private string CallProc(string innerFlag, string innerIndata) =>
            _Grepo.GetInternalPageData(innerFlag + Sep + innerIndata, ProcFlag, ApiPath(), Token());

        // calls the proc; the failures we expect return null instead of an error page.
        // GetInternalPageData throws a plain Exception("Token has expired...") when the API token is old,
        // so that one is matched by its message.
        private string TryCallProc(string innerFlag, string innerIndata)
        {
            try
            {
                return StripResp(CallProc(innerFlag, innerIndata));
            }
            catch (Exception ex) when (ex is WebException or IOException or InvalidOperationException
                                          or UriFormatException or NotSupportedException or RuntimeBinderException)
            {
                _logger.LogError(ex, "Proc call failed (flag {Flag})", innerFlag);
                return null;
            }
            catch (Exception ex) when (ex.Message.StartsWith(TokenExpiredText, StringComparison.Ordinal))
            {
                _logger.LogWarning("API token expired (flag {Flag})", innerFlag);
                return null;
            }
        }

        // the API wraps rows as {"RESP":[...]}; the pages parse what is left after the prefix
        private static string StripResp(string r) => r.Replace(@"{""RESP"":", "");

        private string Token() => HttpContext.Session.GetString("TokenValAPI") ?? "";

        private MenuListModel BuildCommon()
        {
            ViewData["baseurl"] = baseurl;
            ViewData["root"] = rootfolder;

            var userId = HttpContext.Session.GetString(SessionUserKey);
            ViewBag.session = HttpContext.Session.GetString("SessionVal");
            ViewBag.token = HttpContext.Session.GetString("TokenVal");
            ViewData["EmpCode"] = userId;
            ViewData["EmpName"] = HttpContext.Session.GetString("EmpName");
            ViewData["BrID"] = HttpContext.Session.GetString("BrID");

            return (MenuListModel)_Grepo.GetMainMenuData(userId, baseurl, MainHeadID);
        }

        // same rule as the old page: flag 70 returns 111 / 222 when the user may not see this employee
        private bool IsEmpAuthorized(string empId, string userId)
        {
            var r = TryCallProc(FlagPersonal, empId + "~" + userId);
            if (string.IsNullOrWhiteSpace(r))
            {
                return false;
            }

            string first;
            try
            {
                first = FirstCell(r.Trim());
            }
            catch (Newtonsoft.Json.JsonReaderException)
            {
                return false;
            }

            return !string.IsNullOrEmpty(first) && first != "111" && first != "222";
        }

        private static string FirstCell(string json)
        {
            JToken tok;
            try
            {
                tok = JToken.Parse(json);
            }
            catch (Newtonsoft.Json.JsonReaderException)
            {
                tok = JToken.Parse(json.TrimEnd('}'));   // the stray } left after the RESP strip
            }

            var rows = tok as JArray ??
                       (tok as JObject)?.Properties().Select(x => x.Value).OfType<JArray>().FirstOrDefault();
            var row = rows?.FirstOrDefault() as JObject;
            return row?.Properties().FirstOrDefault()?.Value?.ToString();
        }
    }
}
