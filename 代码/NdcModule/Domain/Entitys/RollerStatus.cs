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
    /// 滚筒线状态表
    /// 记录每个滚筒段口的实时状态信息
    /// </summary>
    public class RollerStatus : Entity
    {
        /// <summary>
        /// 主键
        /// </summary>
        public int ID { get; set; }

        /// <summary>
        /// 滚筒段口号（如 "M108", "M109", "M309"）
        /// </summary>
        [MaxLength(50)]
        public string RollerSegmentNo { get; set; }

        /// <summary>
        /// 条码号（7字节栈板条码）
        /// </summary>
        [MaxLength(100)]
        public string? Barcode { get; set; }

        /// <summary>
        /// 货物条码号（14字节货物条码）
        /// </summary>
        [MaxLength(100)]
        public string? CargoBarcode { get; set; }

        /// <summary>
        /// 重量（kg）
        /// </summary>
        public int? Weight { get; set; }

        /// <summary>
        /// 错误码
        /// 0=正常, 1=扫不到码, 2=外形检查失败, 4=超重, 8=其它
        /// </summary>
        public byte? ErrorCode { get; set; }

        /// <summary>
        /// 是否有栈板
        /// 0=无, 1=有
        /// </summary>
        public byte? HasPallet { get; set; }

        /// <summary>
        /// 锁定状态
        /// 0=未锁定, 1=已锁定
        /// </summary>
        public byte? IsLocked { get; set; }

        /// <summary>
        /// 更新时间
        /// </summary>
        public DateTime? UpdateTime { get; set; }

        /// <summary>
        /// 创建时间
        /// </summary>
        public DateTime? CreateTime { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        [MaxLength(500)]
        public string? Remarks { get; set; }

        /// <summary>
        /// 段口名称
        /// </summary>
        [MaxLength(100)]
        public string? SegmentName { get; set; }

        /// <summary>
        /// 任务类型
        /// ServerPackInbound, DCIInbound, ServerPackOutbound, DCIOutbound, DCIFullStack
        /// </summary>
        [MaxLength(50)]
        public string? TaskType { get; set; }

        /// <summary>
        /// 是否启用
        /// </summary>
        public bool IsEnabled { get; set; }

        /// <summary>
        /// 描述
        /// </summary>
        [MaxLength(500)]
        public string? Description { get; set; }

        /// <summary>
        /// 锁定状态（用于配置）
        /// </summary>
        public byte? LockStatus { get; set; }

        /// <summary>
        /// 配置更新时间
        /// </summary>
        public DateTime? ConfigUpdateTime { get; set; }

        public override object[] GetKeys()
        {
            return new object[] { ID };
        }
    }
}
