using System.ComponentModel.DataAnnotations;

namespace Dia_CoreAPI.DTOs.Masters
{
    public class CompanySettingMasterDto
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Enter Name")]
        public string Name { get; set; } = string.Empty;

        [Required(AllowEmptyStrings = true, ErrorMessage = "Enter Value")]
        public string Value { get; set; } = string.Empty;

        public string? Description { get; set; }

        public string? COMMENT { get; set; }

        public int CompanyId { get; set; }        
    }
}
