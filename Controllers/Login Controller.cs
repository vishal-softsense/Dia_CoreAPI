using System;
using System.Threading.Tasks;
using Dia_CoreAPI.DTOs;
using Dia_CoreAPI.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Dia_CoreAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class LoginController : ControllerBase
    {
        private readonly IAuthService _authService;

        public LoginController(IAuthService authService)
        {
            _authService = authService;
        }

        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginDto model)
        {
            try
            {
                var (authResult, errorMessage) = await _authService.AuthenticateAsync(model);

                if (authResult == null)
                {
                    return Unauthorized(new { Success = false, Message = errorMessage });
                }

                if (authResult.IsSubscriptionExpired)
                {
                    return Ok(new
                    {
                        Success = false,
                        IsSubscriptionExpired = true,
                        ShowSubscriptionWarning = false,
                        SubscriptionStatus = authResult.SubscriptionStatus,
                        SubscriptionMessage = authResult.SubscriptionMessage,
                        Message = authResult.SubscriptionMessage,
                        CompanyValidity = authResult.CompanyValidity
                    });
                }

                return Ok(new
                {
                    Success = true,
                    Token = authResult.Token,
                    User = authResult.User,
                    IsSubscriptionExpired = false,
                    ShowSubscriptionWarning = authResult.ShowSubscriptionWarning,
                    SubscriptionStatus = authResult.SubscriptionStatus,
                    SubscriptionMessage = authResult.SubscriptionMessage,
                    CompanyValidity = authResult.CompanyValidity
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new { Success = false, Message = ex.Message });

            }
        }
    }
}
