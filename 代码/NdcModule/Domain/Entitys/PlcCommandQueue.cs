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
    /// PLC 命令队列表
    /// 用于存储待发送到 PLC 的命令
    /// </summary>
    public class PlcCommandQueue : Entity
    {
        /// <summary>
        /// 主键
        /// </summary>
        public long Id { get; set; }

        /// <summary>
        /// 滚筒线号
        /// </summary>
        public string? RollerLineNo { get; set; }

        /// <summary>
        /// 滚筒段口号（如 "M108", "M109"）
        /// </summary>
        [MaxLength(20)]
        public string? RollerSegmentNo { get; set; }

        /// <summary>
        /// 命令码
        /// 0x03=查询, 0x05=锁定/解锁, 0x07=设置目的段
        /// </summary>
        public int CommandCode { get; set; }

        /// <summary>
        /// 参数1（通常是段口号）
        /// </summary>
        [MaxLength(50)]
        public string? Param1 { get; set; }

        /// <summary>
        /// 参数2（锁定状态或目的段号）
        /// </summary>
        [MaxLength(50)]
        public string? Param2 { get; set; }

        /// <summary>
        /// 状态
        /// Pending=待处理, Sending=发送中, Completed=已完成, Failed=失败
        /// </summary>
        [MaxLength(50)]
        public string Status { get; set; }

        /// <summary>
        /// 响应数据（十六进制字符串）
        /// </summary>
        public string? ResponseData { get; set; }

        /// <summary>
        /// 错误消息
        /// </summary>
        [MaxLength(500)]
        public string? ErrorMessage { get; set; }

        /// <summary>
        /// 创建时间
        /// </summary>
        public DateTime CreateTime { get; set; }

        /// <summary>
        /// 更新时间
        /// </summary>
        public DateTime? UpdateTime { get; set; }

        /// <summary>
        /// 完成时间
        /// </summary>
        public DateTime? CompleteTime { get; set; }

        /// <summary>
        /// 重试次数
        /// </summary>
        public int? RetryCount { get; set; }

        /// <summary>
        /// 参数3（扩展参数）
        /// </summary>
        public int? Param3 { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        [MaxLength(500)]
        public string? Remarks { get; set; }

        public override object[] GetKeys()
        {
            return new object[] { Id };
        }
    }
}
