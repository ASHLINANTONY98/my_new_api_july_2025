using AppSuiteMVC.Models.MenuModel;
using AppSuiteMVC.Repository;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json.Linq;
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

        // report flags can only be called through getReportData (with the signed link), never through getAPIData
        private static readonly Dictionary<string, string[]> KindFlags = new()
        {
            ["leave"] = new[] { "151", "152" },
            ["auth"] = new[] { "101" },
            ["short"] = new[] { "100" },
            ["cust"] = new[] { "98", "99" }
        };
        private static readonly Dictionary<string, string> KindAction = new()
        {
            ["leave"] = "Leave_Report",
            ["auth"] = "Penalty_Authorized",
            ["short"] = "Penalty_Short",
            ["cust"] = "Cust_Complaints"
        };
        private static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(30);
        private readonly IDataProtector _protector;

        private sealed record LinkData(string Kind, string Emp, string From, string To);

        // every call goes to proc_mod_hrms_get with p_flag = EMP_PROFILE_MVC and
        // p_pageval = <inner flag> + Sep + <inner indata>   (e.g. "70|123~4567")
        private const string ProcFlag = "EMP_PROFILE_MVC";
        private const string Sep = "|";
        private static readonly Regex EmpRx = new(@"^[0-9]{1,6}$", RegexOptions.None, TimeSpan.FromSeconds(1));
        private static readonly Regex DateRx = new(@"^[0-9]{2}-[A-Za-z]{3}-[0-9]{4}$", RegexOptions.None, TimeSpan.FromSeconds(1));

        public EmpProfileController(
            ILogger<EmpProfileController> logger,
            DecryptionRepo repo, GetDataRepo grepo,
            PostDataRepo Prepo,
            IConfiguration configuration,
            IDataProtectionProvider dataProtection)
        {
            _protector = dataProtection.CreateProtector("EmpProfile.ReportLink.v1");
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
            ReportPage("cust", "CUSTOMER COMPLAINTS RESOLUTION DETAILS", t);

        // the main page asks for a link when a View button is clicked
        public IActionResult ReportLink(string kind, string emp, string range)
        {
            var userId = HttpContext.Session.GetString("UserId");
            if (string.IsNullOrEmpty(userId)) return Unauthorized();
            if (string.IsNullOrEmpty(kind) || !KindFlags.ContainsKey(kind) || !EmpRx.IsMatch(emp ?? ""))
                return BadRequest();

            string from = "", to = "";
            if (kind != "cust")
            {
                var r = (range ?? "").Split('~');
                if (r.Length != 2 || !DateRx.IsMatch(r[0]) || !DateRx.IsMatch(r[1])) return BadRequest();
                from = r[0];
                to = r[1];
            }

            if (!IsEmpAuthorized(emp, userId)) return StatusCode(403);

            var expires = DateTime.UtcNow.Add(LinkLifetime).Ticks;
            var token = _protector.Protect(string.Join("|", kind, emp, from, to, userId, expires));
            return Content(Url.Action(KindAction[kind], "EmpProfile", new { t = token }) ?? "");
        }

        private IActionResult ReportPage(string rpt, string title, string t)
        {
            var userId = HttpContext.Session.GetString("UserId");
            if (string.IsNullOrEmpty(userId)) return RedirectToAction("Dashboard", "Home");

            if (!TryReadLink(t, userId, out var d) || d.Kind != rpt)
                return BadRequest("This link is invalid or has expired. Please open the report again from the Employee Profile page.");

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
            try
            {
                string[] DataArray = (datas ?? "").Split('^');
                if (DataArray.Length < 2) return null;
                string flag = DataArray[0];
                string indata = DataArray[1];
                if (KindFlags.Values.Any(v => v.Contains(flag))) return null;   // report data only via getReportData

                var userId = HttpContext.Session.GetString("UserId") ?? "";
                if (userId == "") return null;

                // the logged-in user always comes from the session, never from the browser
                if (flag == "29")
                {
                    indata = userId + "µ3µ65";
                }
                else
                {
                    var empId = indata.Split('~')[0];
                    if (!EmpRx.IsMatch(empId)) return null;

                    if (flag == "70") indata = empId + "~" + userId;
                }

                string resData = CallProc(flag, indata);
                return StripResp(resData);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "getAPIData failed");
                return null;
            }
        }

        // report data: employee and dates come from the signed token, never from the browser
        public string getReportData(string t, string flag)
        {
            try
            {
                var userId = HttpContext.Session.GetString("UserId") ?? "";
                if (userId == "" || !TryReadLink(t, userId, out var d)) return null;
                if (!KindFlags[d.Kind].Contains(flag) || !IsEmpAuthorized(d.Emp, userId)) return null;

                var indata = d.Kind == "cust" ? d.Emp : d.Emp + "~" + d.From + "~" + d.To;
                string resData = CallProc(flag, indata);
                return StripResp(resData);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "getReportData failed");
                return null;
            }
        }

        // ---------------- helpers ----------------
        // token = kind|emp|from|to|userId|expiryTicks  (encrypted + tamper-proof via Data Protection)
        private bool TryReadLink(string t, string userId, out LinkData data)
        {
            data = new LinkData("", "", "", "");
            try
            {
                var p = _protector.Unprotect(t ?? "").Split('|');
                if (p.Length != 6 || !KindFlags.ContainsKey(p[0])) return false;
                if (p[4] != userId || !long.TryParse(p[5], out var ticks) || ticks < DateTime.UtcNow.Ticks) return false;
                data = new LinkData(p[0], p[1], p[2], p[3]);
                return true;
            }
            catch (Exception)
            {
                return false;   // edited, expired key or not ours
            }
        }

        private string ApiPath() => baseurl + "hrmsmoduleapi/api/HRMSModuleAPI/GetDataHRMS/";
        private string CallProc(string innerFlag, string innerIndata) =>
            _Grepo.GetInternalPageData(innerFlag + Sep + innerIndata, ProcFlag, ApiPath(), Token());

        // the API wraps rows as {"RESP":[...]}; the pages parse what is left after the prefix
        private static string StripResp(string r) => r.Replace(@"{""RESP"":", "");

        private string Token() => HttpContext.Session.GetString("TokenValAPI") ?? "";

        private MenuListModel BuildCommon()
        {
            ViewData["baseurl"] = baseurl;
            ViewData["root"] = rootfolder;

            var userId = HttpContext.Session.GetString("UserId");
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
            try
            {
                string r = CallProc("70", empId + "~" + userId);
                if (string.IsNullOrWhiteSpace(r)) return false;
                r = StripResp(r).Trim();

                JToken tok;
                try { tok = JToken.Parse(r); } catch { tok = JToken.Parse(r.TrimEnd('}')); }

                var arr = tok as JArray ??
                          (tok as JObject)?.Properties().Select(x => x.Value).OfType<JArray>().FirstOrDefault();
                var row = arr?.FirstOrDefault() as JObject;
                var first = row?.Properties().FirstOrDefault()?.Value?.ToString();
                return !string.IsNullOrEmpty(first) && first != "111" && first != "222";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "IsEmpAuthorized failed");
                return false;
            }
        }
    }
}
