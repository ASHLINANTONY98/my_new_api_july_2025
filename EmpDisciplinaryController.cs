using AppSuiteMVC.Models.MenuModel;
using AppSuiteMVC.Repository;
using Microsoft.AspNetCore.Mvc;
using Microsoft.CSharp.RuntimeBinder;
using Newtonsoft.Json.Linq;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace AppSuiteMVC.Controllers
{
    public class EmpDisciplinaryController : Controller
    {
        private readonly ILogger<EmpDisciplinaryController> _logger;
        private readonly GetDataRepo _Grepo;
        private readonly PostDataRepo _Prepo;
        private readonly string baseurl;
        private readonly string rootfolder;

        public string MainHeadID = "1";

        private const string SessionUserKey = "UserId";
        private const string SessionAccessKey = "EmpDisciplinaryAccess";   // set only after the page-permission check passed

        // proc_mod_hrms_get / proc_mod_hrms_post: p_flag = module flag, p_pageval = <inner flag> + Sep + <inner indata>
        private const string GetFlag = "DISC_UPDATE_GET";
        private const string PostFlag = "DISC_UPDATE_POST";
        private const string Sep = "|";
        private const string TokenExpiredText = "Token has expired";

        // inner flags of proc_hrm_disciplinary_action_update
        private const string InnerDetails = "1";
        private const string InnerInsert = "2";
        private const string InnerAccess = "3";
        private const string NoAccessCode = "444";
        private const string NotEligibleCode = "111";
        private const string DoneCode = "111";

        private const int DetailsColumns = 10;
        private const int NoteMaxLength = 50;
        private const string DateFormat = "dd-MMM-yyyy";

        private static readonly Regex EmpRx = new(@"^[0-9]{1,6}$", RegexOptions.None, TimeSpan.FromSeconds(1));
        private static readonly Regex NoteRx = new(@"^[A-Za-z0-9/_. -]{1,50}$", RegexOptions.None, TimeSpan.FromSeconds(1));

        public EmpDisciplinaryController(
            ILogger<EmpDisciplinaryController> logger,
            GetDataRepo grepo,
            PostDataRepo Prepo,
            IConfiguration configuration)
        {
            _logger = logger;
            _Grepo = grepo;
            _Prepo = Prepo;
            baseurl = configuration.GetValue<string>("BasValues:BaseUrl") ?? "";
            rootfolder = configuration.GetValue<string>("BasValues:root") ?? "";
        }

        // ---------------- page ----------------
        public IActionResult Emp_Disciplinary_Action_Update(string datas)
        {
            var userId = CurrentUser();
            if (userId.Length == 0 || !HasPageAccess(userId))
            {
                return RedirectToAction("Dashboard", "Home");
            }

            HttpContext.Session.SetString(SessionAccessKey, userId);   // the two calls below need this mark

            ViewData["baseurl"] = baseurl;
            ViewData["root"] = rootfolder;
            ViewData["HeadName"] = datas;
            ViewData["BrID"] = HttpContext.Session.GetString("BrID");
            ViewData["EmpCode"] = userId;
            ViewData["EmpName"] = HttpContext.Session.GetString("EmpName");

            return View((MenuListModel)_Grepo.GetMainMenuData(userId, baseurl, MainHeadID));
        }

        // ---------------- employee details (replaces the old get_details web method) ----------------
        [HttpGet]
        public IActionResult EmployeeDetails(string emp)
        {
            if (!HasAccessMark(CurrentUser()))
            {
                return Unauthorized();
            }

            if (!EmpRx.IsMatch(emp ?? ""))
            {
                return BadRequest();
            }

            var status = LoadDetails(emp, out var values);
            return Json(new { status, values });
        }

        // ---------------- save (replaces the old Insert web method) ----------------
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Submit(string emp, string noteId, string approvalDate, string effectiveDate)
        {
            if (!HasAccessMark(CurrentUser()))
            {
                return Unauthorized();
            }

            var problem = Validate(emp, noteId, approvalDate, effectiveDate);
            if (problem != null)
            {
                return Json(new { ok = false, message = problem });
            }

            // the employee data is read again here, so the browser cannot send its own name, branch, ...
            if (LoadDetails(emp, out var d) != "found")
            {
                return Json(new { ok = false, message = "Enter Only For Resign/Suspend/Longleave Employees...!" });
            }

            var fields = new[] { emp, d[0], d[1], d[2], d[3], d[4], d[5], d[6], d[7], d[8], noteId.Trim(), approvalDate, effectiveDate };
            var reply = await TryPostProc(InnerInsert + Sep + string.Join("~", fields));
            return Json(IsDone(reply)
                ? new { ok = true, message = "Inserted Successfully!!!" }
                : new { ok = false, message = "Unable to save. Please try again." });
        }

        // ---------------- helpers ----------------
        private string CurrentUser() => HttpContext.Session.GetString(SessionUserKey) ?? "";

        private bool HasAccessMark(string userId) =>
            userId.Length > 0 && HttpContext.Session.GetString(SessionAccessKey) == userId;

        private static string Validate(string emp, string noteId, string approvalDate, string effectiveDate)
        {
            if (!EmpRx.IsMatch(emp ?? "") || !NoteRx.IsMatch((noteId ?? "").Trim()) || noteId.Trim().Length > NoteMaxLength)
            {
                return "Enter all fields";
            }

            return IsDate(approvalDate) && IsDate(effectiveDate) ? null : "Enter all fields";
        }

        private static bool IsDate(string value) =>
            DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

        // "found" | "notEligible" | "missing"; values = name, designation, post, department, branch, area, region, join date, leave date, status
        private string LoadDetails(string emp, out string[] values)
        {
            values = Array.Empty<string>();
            var row = FirstRow(TryGetProc(InnerDetails + Sep + emp));
            if (row == null)
            {
                return "missing";
            }

            var cells = row.Properties()
                .Select(p => p.Value.Type == JTokenType.Null ? "" : p.Value.ToString().Replace('~', ' ').Replace('|', ' '))
                .ToArray();
            if (cells.Length == 1 && cells[0] == NotEligibleCode)
            {
                return "notEligible";
            }

            if (cells.Length < DetailsColumns)
            {
                return "missing";
            }

            values = cells;
            return "found";
        }

        // page permission: module 9 / sub module 200, same rule as the old access web method ("444" = no access)
        private bool HasPageAccess(string userId)
        {
            var row = FirstRow(TryGetProc(InnerAccess + Sep + userId));
            var first = row?.Properties().FirstOrDefault()?.Value?.ToString();
            return !string.IsNullOrEmpty(first) && first != NoAccessCode;
        }

        private static bool IsDone(string reply)
        {
            if (string.IsNullOrWhiteSpace(reply))
            {
                return false;
            }

            var first = FirstRow(reply)?.Properties().FirstOrDefault()?.Value?.ToString();
            return first == DoneCode;
        }

        // the API wraps rows as {"RESP":[...]}; a stray } can be left after the prefix is removed
        private static JObject FirstRow(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var text = raw.Replace(@"{""RESP"":", "").Trim();
            JToken tok;
            try
            {
                tok = JToken.Parse(text);
            }
            catch (Newtonsoft.Json.JsonReaderException)
            {
                try
                {
                    tok = JToken.Parse(text.TrimEnd('}'));
                }
                catch (Newtonsoft.Json.JsonReaderException)
                {
                    return null;
                }
            }

            var rows = tok as JArray ??
                       (tok as JObject)?.Properties().Select(x => x.Value).OfType<JArray>().FirstOrDefault();
            return rows?.FirstOrDefault() as JObject;
        }

        private string TryGetProc(string pageval)
        {
            try
            {
                string res = _Grepo.GetInternalPageData(pageval, GetFlag, baseurl + "hrmsmoduleapi/api/HRMSModuleAPI/GetDataHRMS/", Token());
                return res;
            }
            catch (Exception ex) when (ex is WebException or HttpRequestException or IOException or InvalidOperationException
                                          or UriFormatException or NotSupportedException or RuntimeBinderException)
            {
                _logger.LogError(ex, "Disciplinary get call failed");
                return null;
            }
            catch (Exception ex) when (ex.Message.StartsWith(TokenExpiredText, StringComparison.Ordinal))
            {
                _logger.LogWarning("API token expired");
                return null;
            }
        }

        private async Task<string> TryPostProc(string pageval)
        {
            try
            {
                var response = await _Prepo.PostInternalPageData(pageval, PostFlag, baseurl + "hrmsmoduleapi/api/HRMSModuleAPI/PostDataHRMS", Token());
                return response?.ToString();
            }
            catch (Exception ex) when (ex is WebException or HttpRequestException or IOException or InvalidOperationException
                                          or UriFormatException or NotSupportedException or RuntimeBinderException)
            {
                _logger.LogError(ex, "Disciplinary post call failed");
                return null;
            }
            catch (Exception ex) when (ex.Message.StartsWith(TokenExpiredText, StringComparison.Ordinal))
            {
                _logger.LogWarning("API token expired");
                return null;
            }
        }

        private string Token() => HttpContext.Session.GetString("TokenValAPI") ?? "";
    }
}
