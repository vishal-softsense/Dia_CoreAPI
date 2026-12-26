using Dia_CoreAPI.DTOs.StockAccount;
using Dia_CoreAPI.Services.Interfaces.StockAccount;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Dia_CoreAPI.Controllers.StockAccount
{
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class JewelleryDesignMasterController : ControllerBase
    {
        private readonly IJewDesignMasterService _service;
        private readonly IJewStockMasterService _stockService;

        public JewelleryDesignMasterController(
            IJewDesignMasterService service,
            IJewStockMasterService stockService)
        {
            _service = service;
            _stockService = stockService;
        }

        private string GetUserId() => User.FindFirst("UserID")?.Value ?? "0";
        private string GetUserTypeId() => User.FindFirst("UserTypeId")?.Value ?? "0";

        private string GetCompanyId()
        {
            return User.FindFirst("CompanyID")?.Value
                ?? throw new UnauthorizedAccessException("CompanyID missing from token.");
        }

        private async Task<bool> HasDesignPermissionAsync(string actionType, string companyId)
        {
            var userTypeId = GetUserTypeId();
            int perm = await _service.CheckUserPermissionAsync(userTypeId, "Jew Design Master", actionType, companyId);
            if (perm == 1) return true;

            // Legacy MVC compatibility (SubmitJewDesignData checked "Jewellery Design")
            perm = await _service.CheckUserPermissionAsync(userTypeId, "Jewellery Design", actionType, companyId);
            return perm == 1;
        }

        private async Task<bool> HasDesignReportPermissionAsync(string actionType, string companyId)
        {
            var userTypeId = GetUserTypeId();
            int perm = await _service.CheckUserPermissionAsync(userTypeId, "Jew Design Report", actionType, companyId);
            if (perm == 1) return true;

            perm = await _service.CheckUserPermissionAsync(userTypeId, "Jewellery Design Report", actionType, companyId);
            return perm == 1;
        }

        [HttpGet("report-dropdowns")]
        public async Task<IActionResult> GetDesignReportDropdowns()
        {
            try
            {
                var companyId = GetCompanyId();
                if (!await HasDesignReportPermissionAsync("select", companyId))
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "You are not authorized to perform this task."
                    });
                }

                var designsTask = _service.GetJewDesignListAsync(companyId, "");
                var dropdownTask = _stockService.GetAddMountingStockDataAsync(companyId);

                await Task.WhenAll(designsTask, dropdownTask);

                var designNames = designsTask.Result
                    .Select(d => !string.IsNullOrWhiteSpace(d.DesignName) ? d.DesignName!.Trim() : (d.DesignID ?? string.Empty).Trim())
                    .Where(n => !string.IsNullOrEmpty(n))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(n => n)
                    .ToList();

                return Ok(new
                {
                    Success = true,
                    Data = new
                    {
                        Designs = designNames,
                        DropdownData = dropdownTask.Result
                    }
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }

        [HttpPost("report")]
        public async Task<IActionResult> GetDesignReport([FromBody] JewDesignReportFilterDto? filter)
        {
            try
            {
                var companyId = GetCompanyId();
                if (!await HasDesignReportPermissionAsync("select", companyId))
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "You are not authorized to perform this task."
                    });
                }

                var rows = await _service.GetJewDesignReportAsync(filter ?? new JewDesignReportFilterDto(), companyId);

                return Ok(new
                {
                    Success = true,
                    Data = rows
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }

        [HttpGet("design-list")]
        public async Task<IActionResult> GetDesignList()
        {
            try
            {
                var companyId = GetCompanyId();
                if (!await HasDesignPermissionAsync("select", companyId))
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "You are not authorized to perform this task."
                    });
                }

                var rows = await _service.GetJewDesignListAsync(companyId, "");
                var data = rows.Select(row => new JewDesignListItemDto
                {
                    ID = row.ID,
                    DesignID = row.DesignID ?? string.Empty,
                    DesignName = row.DesignName ?? string.Empty,
                    DesignPriority = row.DesignPriority,
                    MetalType = row.MetalType ?? string.Empty,
                    Purity = row.Purity ?? string.Empty,
                    GrossWeight = row.GrossWeight,
                    NetWeight = row.NetWeight,
                    TotalMetalAmount = row.TotalMetalAmount,
                    TotalDiamondCarat = row.TotalDiamondCarat,
                    TotalDiamondAmount = row.TotalDiamondAmount,
                    TotalStoneCarat = row.TotalStoneCarat,
                    TotalStoneAmount = row.TotalStoneAmount,
                    TotalMakingCharges = row.TotalMakingCharges,
                    FinalAmount = row.FinalAmount
                });

                return Ok(new
                {
                    Success = true,
                    Data = data
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }

        [HttpGet("add-design-data")]
        public async Task<IActionResult> GetAddDesignData()
        {
            try
            {
                var companyId = GetCompanyId();
                if (!await HasDesignPermissionAsync("insert", companyId))
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "You are not authorized to perform this task."
                    });
                }

                var dropdownData = await _stockService.GetAddMountingStockDataAsync(companyId);

                return Ok(new
                {
                    Success = true,
                    Data = dropdownData
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }

        [HttpGet("edit-design-data/{id}")]
        public async Task<IActionResult> GetEditDesignData(long id)
        {
            try
            {
                var companyId = GetCompanyId();
                if (!await HasDesignPermissionAsync("edit", companyId))
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "You are not authorized to perform this task."
                    });
                }

                var dropdownTask = _stockService.GetAddMountingStockDataAsync(companyId);
                var detailsTask = _service.GetJewDesignDetailsAsync(id, companyId);

                await Task.WhenAll(dropdownTask, detailsTask);

                var (data, diamondList, settingList) = detailsTask.Result;
                if (data == null)
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "Jewellery design record not found."
                    });
                }

                IEnumerable<GetJewPurityDto> purityOptions = Enumerable.Empty<GetJewPurityDto>();
                if (!string.IsNullOrWhiteSpace(data.MetalType))
                {
                    purityOptions = await _stockService.GetJewPurityAsync(companyId, data.MetalType);
                }

                return Ok(new
                {
                    Success = true,
                    Data = new
                    {
                        DropdownData = dropdownTask.Result,
                        DesignData = data,
                        DiamondList = diamondList,
                        SettingList = settingList,
                        PurityOptions = purityOptions
                    }
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }

        [HttpGet("design-detail/{id}")]
        public async Task<IActionResult> GetDesignDetail(long id)
        {
            try
            {
                var companyId = GetCompanyId();
                var (data, diamondList, settingList) = await _service.GetJewDesignDetailsAsync(id, companyId);
                if (data == null)
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "Jewellery design record not found."
                    });
                }

                return Ok(new
                {
                    Success = true,
                    Data = new
                    {
                        DesignData = data,
                        DiamondList = diamondList,
                        SettingList = settingList
                    }
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }

        [HttpGet("check-designid")]
        public async Task<IActionResult> CheckDesignId([FromQuery] string designId, [FromQuery] long? excludeId = null)
        {
            try
            {
                var companyId = GetCompanyId();
                var exists = await _service.CheckDesignIdExistsAsync(designId, companyId, excludeId);
                return Ok(new
                {
                    Success = true,
                    Exists = exists
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }

        [HttpPost("save-design")]
        public async Task<IActionResult> SaveDesign([FromBody] SaveJewDesignRequest request)
        {
            try
            {
                if (request == null || request.Design == null)
                {
                    return BadRequest(new
                    {
                        Success = false,
                        Message = "Invalid request data."
                    });
                }

                var companyId = GetCompanyId();
                var userId = GetUserId();
                var model = request.Design;

                if (string.IsNullOrWhiteSpace(model.DesignID))
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "Design Name is required."
                    });
                }

                string actionType = model.ID == 0 ? "insert" : "update";
                string permAction = model.ID == 0 ? "insert" : "edit";

                if (!await HasDesignPermissionAsync(permAction, companyId))
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "You are not authorized to perform this task."
                    });
                }

                bool exists = await _service.CheckDesignIdExistsAsync(
                    model.DesignID,
                    companyId,
                    model.ID > 0 ? model.ID : null);

                if (exists)
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "Design already exists. Please use a different Design."
                    });
                }

                model.CreatedBy = userId;
                model.ModifyBy = userId;
                model.CompanyID = long.Parse(companyId);

                bool saved = await _service.SaveJewDesignAsync(
                    model,
                    request.Diamond ?? new List<DiamondDetails>(),
                    request.Setting ?? new List<SettingDetails>(),
                    actionType,
                    companyId);

                if (!saved)
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "Failed to save jewellery design record."
                    });
                }

                return Ok(new
                {
                    Success = true,
                    Message = actionType == "insert"
                        ? "Jewellery design record saved successfully."
                        : "Jewellery design record updated successfully."
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }

        [HttpDelete("delete-design/{id}")]
        public async Task<IActionResult> DeleteDesign(long id)
        {
            try
            {
                var companyId = GetCompanyId();
                if (!await HasDesignPermissionAsync("delete", companyId))
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "You are not authorized to perform this task."
                    });
                }

                bool deleted = await _service.DeleteJewDesignAsync(id, companyId);
                if (!deleted)
                {
                    return Ok(new
                    {
                        Success = false,
                        Message = "Record not found."
                    });
                }

                return Ok(new
                {
                    Success = true,
                    Message = "Record Deleted."
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new
                {
                    Success = false,
                    Message = ex.Message
                });
            }
        }
    }
}
