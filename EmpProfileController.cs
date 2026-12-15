using AppSuiteMVC.Models.MenuModel;
using AppSuiteMVC.Repository;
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

        // report flags (151/152 leave, 98/99 customer complaints, 100/101 penalty) have no access check
        // in the proc, so every one of them is re-checked here against flag 70
        private static readonly HashSet<string> ReportFlags = new() { "151", "152", "98", "99", "100", "101" };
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
            IConfiguration configuration)
        {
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
        // emp = empid~fromdate~todate   (dates like 01-Apr-2026)
        public IActionResult Leave_Report(string emp) =>
            ReportPage("leave", "LEAVE REPORT", emp, true);

        public IActionResult Penalty_Authorized(string emp) =>
            ReportPage("auth", "AUTHORIZED SIGNATORY PENALTY REPORT", emp, true);

        public IActionResult Penalty_Short(string emp) =>
            ReportPage("short", "EMPLOYEE SHORTLY PENALTY REPORT", emp, true);

        // emp = empid
        public IActionResult Cust_Complaints(string emp) =>
            ReportPage("cust", "CUSTOMER COMPLAINTS RESOLUTION DETAILS", emp, false);

        private IActionResult ReportPage(string rpt, string title, string emp, bool needDates)
        {
            var userId = HttpContext.Session.GetString("UserId");
            if (string.IsNullOrEmpty(userId)) return RedirectToAction("Dashboard", "Home");

            var p = (emp ?? "").Split('~');
            if (!EmpRx.IsMatch(p[0])) return BadRequest("Invalid request");
            if (needDates && (p.Length < 3 || !DateRx.IsMatch(p[1]) || !DateRx.IsMatch(p[2])))
                return BadRequest("Invalid request");

            var model = BuildCommon();
            ViewData["rpt"] = rpt;
            ViewData["RptTitle"] = title;
            ViewData["RptEmp"] = p[0];
            ViewData["RptFrom"] = needDates ? p[1] : "";
            ViewData["RptTo"] = needDates ? p[2] : "";
            ViewData["RptAllowed"] = IsEmpAuthorized(p[0], userId);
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
                    else if (ReportFlags.Contains(flag) && !IsEmpAuthorized(empId, userId))
                        return null;
                }

                string resData = CallProc(flag, indata);
                return resData.Replace(@"{""RESP"":", @"");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "getAPIData failed");
                return null;
            }
        }

        // ---------------- helpers ----------------
        private string ApiPath() => baseurl + "hrmsmoduleapi/api/HRMSModuleAPI/GetDataHRMS/";
        private string CallProc(string innerFlag, string innerIndata) =>
            _Grepo.GetInternalPageData(innerFlag + Sep + innerIndata, ProcFlag, ApiPath(), Token());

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
                r = r.Replace(@"{""RESP"":", "").Trim();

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
