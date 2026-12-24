using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs.Jewellery.JewelleryTransaction;
using Dia_CoreAPI.Services.Interfaces.Jewellery.JewelleryTransaction;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Dia_CoreAPI.Controllers.Jewellery.JewelleryTransaction
{
    [ApiController]
    [Route("api/JewelleryQuotation")]
    [Authorize]
    public class JewelleryQuotationController : ControllerBase
    {
        private readonly IJewelleryQuotationService _service;

        public JewelleryQuotationController(IJewelleryQuotationService service)
        {
            _service = service;
        }

        private string UserTypeId => User.FindFirstValue("UserTypeId") ?? string.Empty;
        private string CompanyId => User.FindFirstValue("CompanyID") ?? string.Empty;
        private string UserId => User.FindFirstValue("UserID") ?? User.FindFirstValue("UserId") ?? "0";

        private async Task<bool> HasPermissionAsync(string actionType)
        {
            // DB TabFormMaster FormID 3138 uses "Jewellery Quatation"
            int perm = await _service.CheckUserPermissionAsync(UserTypeId, "Jewellery Quatation", actionType, CompanyId);
            if (perm == 1) return true;

            perm = await _service.CheckUserPermissionAsync(UserTypeId, "Jewellery Quotation", actionType, CompanyId);
            return perm == 1;
        }

        [HttpGet("list")]
        public async Task<IActionResult> GetList()
        {
            try
            {
                if (!await HasPermissionAsync("select"))
                    return Ok(new { success = false, Data = "You are not authorized to perform this task." });

                var data = await _service.GetListAsync(CompanyId);
                return Ok(new { success = true, Data = data });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpGet("pagedata")]
        public async Task<IActionResult> GetPageData()
        {
            try
            {
                if (!await HasPermissionAsync("insert") && !await HasPermissionAsync("edit") && !await HasPermissionAsync("select"))
                    return Ok(new { success = false, Data = "You are not authorized to perform this task." });

                var data = await _service.GetPageDataAsync(CompanyId);
                return Ok(new { success = true, Data = data });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpGet("detail/{id:int}")]
        public async Task<IActionResult> GetDetail(int id)
        {
            try
            {
                if (!await HasPermissionAsync("edit") && !await HasPermissionAsync("select"))
                    return Ok(new { success = false, Data = "You are not authorized to perform this task." });

                var data = await _service.GetDetailAsync(id, CompanyId);
                if (data == null)
                    return Ok(new { success = false, Data = "Jewellery Quotation not found." });

                return Ok(new { success = true, Data = data });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpGet("stock-list")]
        public async Task<IActionResult> StockList([FromQuery] string? searchby)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(searchby))
                    return Ok(new { success = true, Data = Array.Empty<object>() });

                var data = await _service.SearchStockAsync(searchby, CompanyId);
                return Ok(new { success = true, Data = data });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpPost("lot-detail")]
        public async Task<IActionResult> LotDetail([FromBody] JewelleryQuotationLotRequest request)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(request?.LotNo))
                    return Ok(new { success = false, Data = "Stock ID is required." });

                var data = await _service.GetLotDetailAsync(request.LotNo, request.SBaseRate, request.CurCode, CompanyId);
                return Ok(new { success = true, Data = data });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpGet("item-rates")]
        public async Task<IActionResult> GetItemRates([FromQuery] string stockId)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(stockId))
                    return Ok(new { success = true, Data = Array.Empty<object>() });

                var data = await _service.GetItemRatesAsync(stockId, CompanyId);
                return Ok(new { success = true, Data = data });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpPost("get-item-from-list")]
        public async Task<IActionResult> GetItemFromList([FromBody] JewelleryQuotationGetItemFromListRequest request)
        {
            try
            {
                var data = await _service.GetItemFromListAsync(request, CompanyId);
                return Ok(new { success = true, Data = data });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpPost("add")]
        public async Task<IActionResult> Add([FromBody] JewelleryQuotationSaveRequest request)
        {
            try
            {
                if (!await HasPermissionAsync("insert"))
                    return Ok(new { success = false, Data = "You are not authorized to perform this task." });

                var result = await _service.AddAsync(request, UserId, CompanyId);
                return Ok(new { success = result.Success, Data = result.Message });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpPost("edit")]
        public async Task<IActionResult> Edit([FromBody] JewelleryQuotationSaveRequest request)
        {
            try
            {
                if (!await HasPermissionAsync("edit"))
                    return Ok(new { success = false, Data = "You are not authorized to perform this task." });

                var result = await _service.EditAsync(request, UserId, CompanyId);
                return Ok(new { success = result.Success, Data = result.Message });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpPost("delete")]
        public async Task<IActionResult> Delete([FromBody] JewelleryQuotationDeleteRequest request)
        {
            try
            {
                if (!await HasPermissionAsync("delete"))
                    return Ok(new { success = false, Data = "You are not authorized to perform this task." });

                var result = await _service.DeleteAsync(request.Id, UserId, CompanyId);
                return Ok(new { success = result.Success, Data = result.Message });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }

        [HttpGet("print-view/{invNo}")]
        public async Task<IActionResult> PrintView(string invNo)
        {
            try
            {
                if (!await HasPermissionAsync("select"))
                    return Ok(new { success = false, Data = "You are not authorized to perform this task." });

                var data = await _service.GetPrintViewAsync(invNo, CompanyId);
                if (data == null)
                    return Ok(new { success = false, Data = "Quotation not found." });

                return Ok(new { success = true, Data = data });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, Data = ex.Message });
            }
        }
    }
}
