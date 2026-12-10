namespace Dia_CoreAPI.DTOs.ParcelDashboard
{
    public class ParcelBestSellerDto
    {
        public decimal YearNumber { get; set; }
        public decimal MonthNumber { get; set; }
        public string Seller { get; set; } = string.Empty;
        public string Month { get; set; } = string.Empty;
        public decimal Sales { get; set; }
        public decimal PLPerOnPurAmount { get; set; }
    }

    public class ParcelTopBrokerDto
    {
        public string Broker { get; set; } = string.Empty;
        public decimal YearNumber { get; set; }
        public decimal MonthNumber { get; set; }
        public decimal PurchaseCost { get; set; }
        public decimal PL { get; set; }
        public decimal Sales { get; set; }
        public decimal PLPerOnPurAmount { get; set; }
        public decimal Cts { get; set; }
        public decimal RecievableUsd { get; set; }
        public decimal RecievableInr { get; set; }
    }

    public class ParcelOverDueInvoiceCountDto
    {
        public decimal OverDueInvoice { get; set; }
    }

    public class ParcelSalesByCountryDto
    {
        public string CountryID { get; set; } = string.Empty;
        public string CountryName { get; set; } = string.Empty;
        public decimal YearNumber { get; set; }
        public decimal MonthNumber { get; set; }
        public string Month { get; set; } = string.Empty;
        public decimal PurchaseCost { get; set; }
        public decimal PL { get; set; }
        public decimal Sales { get; set; }
        public decimal PLPerOnPurAmount { get; set; }
    }

    public class ParcelTopCustomerDto
    {
        public long PartyCode { get; set; }
        public string Customer { get; set; } = string.Empty;
        public decimal YearNumber { get; set; }
        public decimal MonthNumber { get; set; }
        public string Month { get; set; } = string.Empty;
        public decimal PurchaseCost { get; set; }
        public decimal PL { get; set; }
        public decimal Sales { get; set; }
        public decimal PLPerOnPurAmount { get; set; }
        public decimal Cts { get; set; }
        public decimal RecievableUSD { get; set; }
        public decimal RecievableINR { get; set; }
        public decimal InvAmt { get; set; }
        public decimal PendingAmt { get; set; }
        public decimal TotalCredit { get; set; }
        public decimal OutstandingAmt { get; set; }
        public decimal PendingMemoAmt { get; set; }
    }

    public class ParcelTopPayableDto
    {
        public long PartyCode { get; set; }
        public string Customer { get; set; } = string.Empty;
        public decimal YearNumber { get; set; }
        public decimal MonthNumber { get; set; }
        public string Month { get; set; } = string.Empty;
        public decimal PurchaseCost { get; set; }
        public decimal PL { get; set; }
        public decimal Sales { get; set; }
        public decimal PLPerOnPurAmount { get; set; }
        public decimal Cts { get; set; }
        public decimal RecievableUSD { get; set; }
        public decimal RecievableINR { get; set; }
        public decimal InvAmt { get; set; }
        public decimal PendingAmt { get; set; }
        public decimal TotalCredit { get; set; }
        public decimal OutstandingAmt { get; set; }
        public decimal PendingMemoAmt { get; set; }
    }

    public class ParcelOverDueSaleDetailDto
    {
        public int Code { get; set; }
        public int InvNo { get; set; }
        public string InvDate { get; set; } = string.Empty;
        public string DueDate { get; set; } = string.Empty;
        public string Customer { get; set; } = string.Empty;
        public decimal TotCts { get; set; }
        public decimal InvoiceAmount { get; set; }
        public decimal PaidAmount { get; set; }
        public decimal RemainingAmount { get; set; }
        public int OverdueDays { get; set; }
        public decimal OverDueInvoice { get; set; }
        public string TrnType { get; set; } = string.Empty;
    }

    public class ParcelMemoOutLotDto
    {
        public long ItemCode { get; set; }
        public string LotNo { get; set; } = string.Empty;
        public string Shape { get; set; } = string.Empty;
        public string Size { get; set; } = string.Empty;
        public string Color { get; set; } = string.Empty;
        public string Clarity { get; set; } = string.Empty;
        public string Sieve { get; set; } = string.Empty;
        public string Party { get; set; } = string.Empty;
        public int MemoCount { get; set; }
        public string MemoNo { get; set; } = string.Empty;
        public decimal IssuedCts { get; set; }
        public decimal PendingCts { get; set; }
        public decimal Rate { get; set; }
        public decimal PendingAmt { get; set; }
    }
}
