using Dia_CoreAPI.Models;

namespace Dia_CoreAPI.DTOs
{
    public class AuthResponseDto
    {
        public string Token { get; set; } = string.Empty;
        public LoginResponseModel User { get; set; } = new();
        public bool IsSubscriptionExpired { get; set; }
        public bool ShowSubscriptionWarning { get; set; }
        public string SubscriptionStatus { get; set; } = "valid";
        public string SubscriptionMessage { get; set; } = string.Empty;
        public string CompanyValidity { get; set; } = string.Empty;
    }
}
