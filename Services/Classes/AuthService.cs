using System.Threading.Tasks;
using Dia_CoreAPI.DTOs;
using Dia_CoreAPI.Repositories.Interfaces;
using Dia_CoreAPI.Services.Interfaces;

namespace Dia_CoreAPI.Services.Classes
{
    public class AuthService : IAuthService
    {
        private readonly IUserRepository _userRepository;
        private readonly ISecurityService _securityService;
        private readonly IJwtService _jwtService;

        public AuthService(
            IUserRepository userRepository,
            ISecurityService securityService,
            IJwtService jwtService)
        {
            _userRepository = userRepository;
            _securityService = securityService;
            _jwtService = jwtService;
        }

        public async Task<(AuthResponseDto? Result, string ErrorMessage)> AuthenticateAsync(LoginDto model)
        {
            // Encrypt input password
            string encryptedPassword = _securityService.EncryptPassword(model.Password);

            // Fetch matching user from the database via repository (verifying password)
            var (user, companyValidity, remainingDays, errorMessage) =
                await _userRepository.GetUserByCredentialsAsync(model.Username, encryptedPassword, model.CompanyId);
            if (user == null)
            {
                return (null, errorMessage);
            }

            // MVC LoginController validity logic:
            // days <= 0 -> expired (block login, no token)
            // 0 < days <= 30 -> expiring warning (allow login after popup confirmation)
            // days > 30 -> valid (allow login directly)
            if (remainingDays.HasValue && remainingDays.Value <= 0)
            {
                return (new AuthResponseDto
                {
                    IsSubscriptionExpired = true,
                    ShowSubscriptionWarning = false,
                    SubscriptionStatus = "expired",
                    SubscriptionMessage = "Your validity is expired.Please Contact developer team to renew your subscription.",
                    CompanyValidity = companyValidity
                }, string.Empty);
            }

            // Generate JWT Token for authenticated user
            string token = _jwtService.GenerateToken(user);
            bool isExpiring = remainingDays.HasValue && remainingDays.Value > 0 && remainingDays.Value <= 30;

            var result = new AuthResponseDto
            {
                Token = token,
                User = user,
                IsSubscriptionExpired = false,
                ShowSubscriptionWarning = isExpiring,
                SubscriptionStatus = isExpiring ? "expiring" : "valid",
                SubscriptionMessage = isExpiring
                    ? $"Your validity will expired on : {companyValidity}. Please Contact developer team to renew your subscription."
                    : string.Empty,
                CompanyValidity = companyValidity
            };

            return (result, string.Empty);
        }
    }
}
