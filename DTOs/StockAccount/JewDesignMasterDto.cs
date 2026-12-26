using System.ComponentModel.DataAnnotations;

namespace Dia_CoreAPI.DTOs.StockAccount
{
    public class JewDesignMasterDto
    {
        [Key]
        public long ID { get; set; }
        public string? DesignID { get; set; }
        public string? DesignName { get; set; }
        public float DesignPriority { get; set; }
        public string? Category { get; set; }
        public string? SubCategory { get; set; }
        public string? JewSize { get; set; }
        public string? MetalType { get; set; }
        public string? Color { get; set; }
        public string? Purity { get; set; }
        public double PureRatio { get; set; }
        public double GrossWeight { get; set; }
        public double NetWeight { get; set; }
        public double MetalPriceGm { get; set; }
        public string? MakingType { get; set; }
        public float MakingRate { get; set; }
        public float MakingCharges { get; set; }
        public float SettingCharges { get; set; }
        public float TotalSettingCharges { get; set; }
        public float HandlingChargesPerCarat { get; set; }
        public float HandlingCarat { get; set; }
        public float TotalHandlingCharges { get; set; }
        public string? JewelleryCertificate { get; set; }
        public string? JewelleryCerNo { get; set; }
        public float TotalCertificateCharges { get; set; }
        public float OtherCharges { get; set; }
        public float HallmarkCharges { get; set; }
        public double TotalMetalAmount { get; set; }
        public double TotalDiamondAmount { get; set; }
        public double TotalDiamondCarat { get; set; }
        public double TotalStoneCarat { get; set; }
        public double TotalStoneAmount { get; set; }
        public double TotalMakingCharges { get; set; }
        public double FinalAmount { get; set; }
        public string? ImagePath { get; set; }
        public string? VideoPath { get; set; }
        public string? CertPath { get; set; }
        public List<string> ImageDriveLinks { get; set; } = new();
        public List<string> VideoDriveLinks { get; set; } = new();
        public int TotalDiamondQty { get; set; }
        public int TotalStoneQty { get; set; }
        public string? Description { get; set; }
        public string? CreatedBy { get; set; }
        public string? CreatedOn { get; set; }
        public string? ModifyBy { get; set; }
        public string? ModifyOn { get; set; }
        public long CompanyID { get; set; }
    }

    public class JewDesignListItemDto
    {
        public long ID { get; set; }
        public string DesignID { get; set; } = string.Empty;
        public string DesignName { get; set; } = string.Empty;
        public float DesignPriority { get; set; }
        public string MetalType { get; set; } = string.Empty;
        public string Purity { get; set; } = string.Empty;
        public double GrossWeight { get; set; }
        public double NetWeight { get; set; }
        public double TotalMetalAmount { get; set; }
        public double TotalDiamondCarat { get; set; }
        public double TotalDiamondAmount { get; set; }
        public double TotalStoneCarat { get; set; }
        public double TotalStoneAmount { get; set; }
        public double TotalMakingCharges { get; set; }
        public double FinalAmount { get; set; }
    }

    public class SaveJewDesignRequest
    {
        public JewDesignMasterDto Design { get; set; } = new();
        public List<DiamondDetails> Diamond { get; set; } = new();
        public List<SettingDetails> Setting { get; set; } = new();
    }

    public class JewDesignReportFilterDto
    {
        public string? DesignName { get; set; }
        public string? Category { get; set; }
        public string? SubCategory { get; set; }
        public string? MetalType { get; set; }
        public string? Purity { get; set; }
        public string? Color { get; set; }
    }

    public class JewDesignReportRowDto
    {
        public long ID { get; set; }
        public string? DesignID { get; set; }
        public string? ImagePath { get; set; }
        public string? DesignName { get; set; }
        public string? Category { get; set; }
        public string? SubCategory { get; set; }
        public string? MetalType { get; set; }
        public string? Color { get; set; }
        public string? Purity { get; set; }
        public double GrossWeight { get; set; }
        public double NetWeight { get; set; }
        public double Rate { get; set; }
        public double TotalMetalAmount { get; set; }
        public double? TotalStoneCarat { get; set; }
        public double? TotalStoneAmount { get; set; }
        public float? MakingCharges { get; set; }
        public float? TotalSettingCharges { get; set; }
        public float? TotalHandlingCharges { get; set; }
        public float? TotalCertificateCharges { get; set; }
        public float? OtherCharges { get; set; }
        public float? HallmarkCharges { get; set; }
        public double FinalAmount { get; set; }

        public string? DiamondStockID { get; set; }
        public string? DiamondShape { get; set; }
        public int DiamondPcs { get; set; }
        public double DiamondCarat { get; set; }
        public double DiamondPrice { get; set; }
        public double DiamondAmount { get; set; }

        public string? StoneStockID { get; set; }
        public int StonePcs { get; set; }
        public double StoneCarat { get; set; }
        public double StonePrice { get; set; }
        public double StoneAmount { get; set; }
    }
}

