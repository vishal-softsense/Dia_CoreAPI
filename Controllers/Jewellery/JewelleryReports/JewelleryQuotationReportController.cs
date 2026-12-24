using System;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.Jewellery.JewelleryReports;
using Dia_CoreAPI.Services.Interfaces.Jewellery.JewelleryReports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Dia_CoreAPI.Controllers.Jewellery.JewelleryReports
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class JewelleryQuotationReportController : ControllerBase
    {
        private readonly IJewelleryQuotationReportService _service;

        public JewelleryQuotationReportController(IJewelleryQuotationReportService service)
        {
            _service = service;
        }

        private string GetUserTypeId() => User.FindFirst("UserTypeId")?.Value ?? "0";

        private string GetCompanyId()
        {
            return User.FindFirst("CompanyID")?.Value ?? throw new UnauthorizedAccessException("CompanyID missing from token.");
        }

        private async Task<bool> HasReportPermissionAsync(string companyId)
        {
            var userTypeId = GetUserTypeId();
            string[] formNames = { "JewelleryQuotationReport", "Jewellery Quotation Report", "Jewellery Quatation Report", "Jew Stock Report" };
            foreach (var formName in formNames)
            {
                if (await _service.CheckUserPermissionAsync(userTypeId, formName, "select", companyId) == 1)
                    return true;
            }
            return false;
        }

        [HttpPost("search")]
        [HttpPost("jewellery-quotation-search-result")]
        public async Task<IActionResult> GetJewelleryQuotationReport([FromBody] JewelleryStockSearchFilterDto filter)
        {
            try
            {
                var companyId = GetCompanyId();
                if (!await HasReportPermissionAsync(companyId))
                {
                    return Ok(new { Success = false, Message = "You are not authorized to perform this task." });
                }

                var data = await _service.GetJewelleryQuotationReportAsync(filter, companyId);
                return Ok(new { Success = true, Data = data });
            }
            catch (Exception ex)
            {
                return BadRequest(new { Success = false, Message = ex.Message });
            }
        }

        [HttpGet("dropdowns")]
        public async Task<IActionResult> GetDropdowns()
        {
            try
            {
                var companyId = GetCompanyId();
                var dropdowns = await _service.GetJewelleryQuotationDropdownsAsync(companyId);
                return Ok(new { Success = true, Data = dropdowns });
            }
            catch (Exception ex)
            {
                return BadRequest(new { Success = false, Message = ex.Message });
            }
        }

        [HttpPost("stock-ids")]
        public async Task<IActionResult> GetStockIds([FromBody] JewelleryStockIdsRequestDto request)
        {
            try
            {
                var companyId = GetCompanyId();
                var data = await _service.GetStockIdsAsync(request?.SearchText ?? "", companyId);
                return Ok(data);
            }
            catch (Exception ex)
            {
                return BadRequest(new { Success = false, Message = ex.Message });
            }
        }
    }
}
