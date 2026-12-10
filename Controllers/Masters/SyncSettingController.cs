using Dia_CoreAPI.DTOs.Masters;
using Dia_CoreAPI.DTOs.Parcel.Parcel_Reports;
using Dia_CoreAPI.Models;
using Dia_CoreAPI.Services.Interfaces.Masters;
using Dia_CoreAPI.Utilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Dia_CoreAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class SyncSettingController : ControllerBase
    {
        private readonly ISyncSettingService _syncSettingService;

        public SyncSettingController(ISyncSettingService syncSettingService)
        {
            _syncSettingService = syncSettingService;
        }

        private string GetUserId() => HttpContext.User.FindFirst("UserID")?.Value ?? "0";
        private string GetUserTypeId() => HttpContext.User.FindFirst("UserTypeId")?.Value ?? "0";
        private string GetCompanyId() => HttpContext.User.FindFirst("CompanyID")?.Value ?? "0";

        [HttpGet("list-sync")]
        public async Task<IActionResult> GetSync(
            [FromQuery] int companyId = 0)
        {
            try
            {
                var tokenCompanyIdStr = GetCompanyId();
                int resolvedCompanyId = int.TryParse(tokenCompanyIdStr, out int tokenCid) && tokenCid > 0
                    ? tokenCid
                    : companyId;

                int permission =
                await _syncSettingService.CheckUserPermissionAsync(GetUserTypeId(), "SyncMaster", "select", tokenCompanyIdStr);


                if (permission != 1)
                {
                    return Unauthorized(new
                    {
                        Success = false,
                        Message = "You are not authorized to perform this task."
                    });
                }

                var result = await _syncSettingService.GetSyncAsync(resolvedCompanyId);

                if (!result.Success)
                    return BadRequest(result);

                return Ok(result);
            }
            catch (Exception ex)
            {
                return BadRequest(new ApiResponse
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }

        [HttpPost("save-sync")]
        public async Task<IActionResult> SaveSync([FromBody] ProviderSettings model, [FromQuery] int enable = -1)
        {
            try
            {
                // Permission Check (allow insert or edit for upsert)
                string permAction = model != null && model.code > 0 ? "edit" : "insert";
                int permission = await _syncSettingService.CheckUserPermissionAsync(GetUserTypeId(), "SyncMaster", permAction, GetCompanyId());
                if (permission != 1)
                {
                    permission = await _syncSettingService.CheckUserPermissionAsync(
                        GetUserTypeId(),
                        "SyncMaster",
                        permAction == "edit" ? "insert" : "edit",
                        GetCompanyId());
                }

                if (permission != 1)
                {
                    return Ok(new ApiResponse
                    {
                        Success = false,
                        Message = "You are not authorized to perform this task."
                    });
                }

                if (enable == 0 || enable == 1)
                {
                    model.enabled = enable == 1;
                }

                var result = await _syncSettingService.SaveSyncAsync(
                    model,
                    GetCompanyId(),
                    GetCompanyName(),
                    GetConnectionString());

                if (!result.Success)
                    return BadRequest(result);

                return Ok(result);
            }
            catch (Exception ex)
            {
                return BadRequest(new ApiResponse
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }

        [HttpPost("build-where")]
        public async Task<IActionResult> BuildWhereCondition([FromBody] ParcelStockSearchReportFilterDto? filter)
        {
            try
            {
                int permission = await _syncSettingService.CheckUserPermissionAsync(
                    GetUserTypeId(),
                    "SyncMaster",
                    "select",
                    GetCompanyId());

                if (permission != 1)
                {
                    return Ok(new ApiResponse
                    {
                        Success = false,
                        Message = "You are not authorized to perform this task."
                    });
                }

                string whereCondition = ParcelStockFilterHelper.BuildWhere(filter).Trim();
                return Ok(new ApiResponse
                {
                    Success = true,
                    Message = "Success",
                    Data = new { whereCondition }
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new ApiResponse
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }
        #region Helper Methods



        private string GetCompanyName()
        {
            return User.FindFirst("CompanyName")?.Value ?? "";
        }

        private string GetConnectionString()
        {
            return User.FindFirst("SqlConnection")?.Value ?? "";
        }



        #endregion
    }

    //[HttpPost("save-sync")]
    //public async Task<IActionResult> SaveSync(
    //    [FromBody] ProviderSettings model,
    //    [FromQuery] int companyId,
    //    [FromQuery] string companyName,
    //    [FromQuery] string sqlConnection,
    //    [FromQuery] int enable)
    //{
    //    try
    //    {
    //        var permission = await _syncSettingService.CheckUserPermissionAsync(GetUserTypeId(), "SyncMaster", "insert", GetCompanyId());

    //        if (permission != 1)
    //        {
    //            return Unauthorized(new
    //            {
    //                Success = false,
    //                Message = "You are not authorized to perform this task."
    //            });
    //        }

    //        if (!ModelState.IsValid)
    //        {
    //            return BadRequest(new ApiResponse
    //            {
    //                Success = false,
    //                Message = "Invalid Request"
    //            });
    //        }



    //        var result = await _syncSettingService.SaveSyncAsync(
    //            model,
    //            companyId,
    //            companyName,
    //            sqlConnection,enable);

    //        if (!result.Success)
    //            return BadRequest(result);

    //        return Ok(result);
    //    }
    //    catch (Exception ex)
    //    {
    //        return BadRequest(new ApiResponse
    //        {
    //            Success = false,
    //            Message = ex.Message
    //        });
    //    }
    //}
}
