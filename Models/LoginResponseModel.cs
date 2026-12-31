namespace Dia_CoreAPI.Models
{
    public class LoginResponseModel
    {
        public int UserID { get; set; }
        public string Title { get; set; } = string.Empty;
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public int UserTypeId { get; set; }
        public string UserRole { get; set; } = string.Empty;
        public int CompanyID { get; set; }
        public string ProfileImage { get; set; } = string.Empty;
        public string CaratFormatNew { get; set; } = "0.00";
        public string SolitaireCaratFormat { get; set; } = "0.00";
        public string ParcelCaratFormat { get; set; } = "0.00";
        public string ItemNameFormat { get; set; } = string.Empty;
    }
}