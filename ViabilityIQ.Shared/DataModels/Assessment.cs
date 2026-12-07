using Dapper.Contrib.Extensions;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Linq;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Threading.Tasks;
using ViabilityIQ.Shared.DataModelsInterfaces;
using ViabilityIQ.Shared.SharedModels;

namespace ViabilityIQ.Shared.DataModels
{

    [Table("tblAssessments")]
    public class Assessment : IEntity, IAuditableEntity, ISortableEntity, ITenantEntity
    {
        [Dapper.Contrib.Extensions.Key] public long AssessmentId { get; set; }
        public long? TenantId { get; set; }
        [Computed] public string? CaseNumber { get; set; }
        public long BranchId { get; set; }
        [Computed] public int CaseYear { get; set; }
        [Computed] public int CaseSequence { get; set; }

        [Required(ErrorMessage ="Assessment type is required")]
        public long AssessmentTypeId { get; set; }      //Either Cash Business OR Credit Business; Cash Business does not have Debtors/creditors        

        public int AssessmentModeId { get; set; } = (int)AssessmentMode.Trading;
        public int ManufacturingInputMethodId { get; set; } =
            (int)ManufacturingInputMethod.MonthlyEstimates;
        public string CountryCode { get; set; } = "ZA";
        public string CurrencyCode { get; set; } = "ZAR";
        public string CultureName { get; set; } = "en-ZA";

        [Required(ErrorMessage ="Business being assessed must be specified.")]
        [Range(1, long.MaxValue, ErrorMessage = "Select an active business.")]
        public long BusinessId { get; set; }

        [Required(ErrorMessage ="Specify starting date")]
        public DateTime? AssessmentStartDate { get; set; } = DateTime.UtcNow;
        public DateTime? AssessmentFinishDate { get; set; } = DateTime.UtcNow.AddDays(25); //Assessment is expected to take 3 working weeks


        //VAT SECTION
        public long VATRate { get; set; }        //Universal VAT rate for the assessment

        //OPENING BALANCES SECTION
        public decimal OpeningBalance_Assets { get; set; }
        public decimal OpeningBalance_Bank { get; set; }        
        public decimal InterestOnOverDraft { get; set; } = 0;
        public decimal DepreciationProjectedAmount { get; set; } = 0;       
        public decimal OpeningOtherCurrentAssets { get; set; }
        public decimal OpeningOtherCurrentLiabilities { get; set; }
        public decimal OpeningShareCapital { get; set; }
        public decimal OpeningRetainedEarnings { get; set; }
        public decimal OpeningVatPayable { get; set; }
        public decimal OpeningVatRefundable { get; set; }
        [Range(typeof(decimal), "0", "79228162514264337593543950335")]
        public decimal? ClosingStock_Month_1 { get; set; }
        [Range(typeof(decimal), "0", "79228162514264337593543950335")]
        public decimal? ClosingStock_Month_2 { get; set; }
        [Range(typeof(decimal), "0", "79228162514264337593543950335")]
        public decimal? ClosingStock_Month_3 { get; set; }
        [Range(typeof(decimal), "0", "79228162514264337593543950335")]
        public decimal? ClosingStock_Month_4 { get; set; }
        [Range(typeof(decimal), "0", "79228162514264337593543950335")]
        public decimal? ClosingStock_Month_5 { get; set; }
        [Range(typeof(decimal), "0", "79228162514264337593543950335")]
        public decimal? ClosingStock_Month_6 { get; set; }
        [Range(typeof(decimal), "0", "79228162514264337593543950335")]
        public decimal? ClosingStock_Month_7 { get; set; }
        [Range(typeof(decimal), "0", "79228162514264337593543950335")]
        public decimal? ClosingStock_Month_8 { get; set; }
        [Range(typeof(decimal), "0", "79228162514264337593543950335")]
        public decimal? ClosingStock_Month_9 { get; set; }
        [Range(typeof(decimal), "0", "79228162514264337593543950335")]
        public decimal? ClosingStock_Month_10 { get; set; }
        [Range(typeof(decimal), "0", "79228162514264337593543950335")]
        public decimal? ClosingStock_Month_11 { get; set; }
        [Range(typeof(decimal), "0", "79228162514264337593543950335")]
        public decimal? ClosingStock_Month_12 { get; set; }

        //DIRECTORS WAGES SECTION
        public decimal MonthlyDirectorWagesAmountTotal { get; set; }
        public decimal MonthlyDirectorWagesAmount { get; set; }
        public int NumberOfDirectors { get; set; }  
        public long StatusId { get; set; }
        public long ProgressPercentage { get; set; }
        public long blStock { get; set; }
        public long blDebtorsCreditors { get; set; }
        public long blExpenses { get; set; }
        public long blSales { get; set; }
        public long blVat { get; set; }
        public string? Remarks { get; set; }
        public bool Active { get; set; }
        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
        public long CreatedBy { get; set; }
        public DateTime ModifiedDate { get; set; } = DateTime.UtcNow;
        public long ModifiedBy { get; set; }
        public DateTime? CompletedDate { get; set; }
        public long? CompletedBy { get; set; }
        public DateTime? ReopenedDate { get; set; }
        public long? ReopenedBy { get; set; }
        public string? CompletedProjectionSnapshotJson { get; set; }

        long IEntity.Id => AssessmentId;
        string ISortableEntity.DisplayName => CaseNumber ?? string.Empty;       //Generated by the system

        [Write(false)]
        public decimal?[] MonthlyClosingStockValues
        {
            get =>
            [
                ClosingStock_Month_1, ClosingStock_Month_2, ClosingStock_Month_3,
                ClosingStock_Month_4, ClosingStock_Month_5, ClosingStock_Month_6,
                ClosingStock_Month_7, ClosingStock_Month_8, ClosingStock_Month_9,
                ClosingStock_Month_10, ClosingStock_Month_11, ClosingStock_Month_12
            ];
            set
            {
                if (value is null || value.Length != 12)
                    throw new ArgumentException("MonthlyClosingStockValues array must have exactly 12 elements.");

                ClosingStock_Month_1 = value[0];
                ClosingStock_Month_2 = value[1];
                ClosingStock_Month_3 = value[2];
                ClosingStock_Month_4 = value[3];
                ClosingStock_Month_5 = value[4];
                ClosingStock_Month_6 = value[5];
                ClosingStock_Month_7 = value[6];
                ClosingStock_Month_8 = value[7];
                ClosingStock_Month_9 = value[8];
                ClosingStock_Month_10 = value[9];
                ClosingStock_Month_11 = value[10];
                ClosingStock_Month_12 = value[11];
            }
        }

        public decimal? GetClosingStock(int month) =>
            month is >= 1 and <= 12
                ? MonthlyClosingStockValues[month - 1]
                : throw new ArgumentOutOfRangeException(nameof(month));
    }
}
