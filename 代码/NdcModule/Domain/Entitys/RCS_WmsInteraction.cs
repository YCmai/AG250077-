using AciModule.Domain.Shared;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Volo.Abp.Domain.Entities;

namespace AciModule.Domain.Entitys
{
    /// <summary>
    /// RCS 与 WMS 交互记录表
    /// 用于记录 RCS 与上位机（WMS）之间的交互请求和响应
    /// </summary>
    public class RCS_WmsInteraction : Entity
    {
        /// <summary>
        /// 主键
        /// </summary>
        public int ID { get; set; }

        /// <summary>
        /// 交互类型
        /// 1=请求分配储位, 2=请求出库, 3=任务完成通知, 4=异常通知
        /// </summary>
        public int InteractionType { get; set; }

        /// <summary>
        /// 请求ID（唯一标识）
        /// </summary>
        [MaxLength(50)]
        public string? RequestId { get; set; }

        /// <summary>
        /// 段口号（如 "M108", "M109"）
        /// </summary>
        [MaxLength(50)]
        public string? SegmentNo { get; set; }

        /// <summary>
        /// 栈板号
        /// </summary>
        [MaxLength(50)]
        public string? PalletNo { get; set; }

        /// <summary>
        /// 重量（kg）
        /// </summary>
        public int? Weight { get; set; }

        /// <summary>
        /// 储位编号（WMS 分配的储位）
        /// </summary>
        [MaxLength(50)]
        public string? LocationNo { get; set; }

        /// <summary>
        /// 出库任务号（WMS 分配的出库任务号）
        /// </summary>
        [MaxLength(50)]
        public string? OutboundTaskNo { get; set; }

        /// <summary>
        /// 基础栈板号（用于母栈板任务）
        /// </summary>
        [MaxLength(50)]
        public string? BasePalletNo { get; set; }

        /// <summary>
        /// 任务号（RCS 内部任务号）
        /// </summary>
        [MaxLength(50)]
        public string? TaskNo { get; set; }

        /// <summary>
        /// 储位ID（内部使用）
        /// </summary>
        public int? LocationId { get; set; }

        /// <summary>
        /// 任务类型
        /// ServerPackInbound, DCIInbound, ServerPackOutbound, DCIOutbound, DCIFullStack
        /// </summary>
        [MaxLength(50)]
        public string TaskType { get; set; }

        /// <summary>
        /// 错误描述
        /// </summary>
        [MaxLength(500)]
        public string? ErrorDescription { get; set; }

        /// <summary>
        /// 状态
        /// 0=待处理, 1=处理中, 2=已完成, 3=失败
        /// </summary>
        public int Status { get; set; }

        /// <summary>
        /// 创建时间
        /// </summary>
        public DateTime CreateTime { get; set; }

        /// <summary>
        /// 更新时间
        /// </summary>
        public DateTime? UpdateTime { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        [MaxLength(500)]
        public string? Remarks { get; set; }

        /// <summary>
        /// 货物条码（14字节）
        /// </summary>
        [MaxLength(50)]
        public string? CargoBarcode { get; set; }

        public override object[] GetKeys()
        {
            return new object[] { ID };
        }
    }
}
