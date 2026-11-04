using System;
using System.ComponentModel.DataAnnotations;
using Volo.Abp.Domain.Entities;

namespace AciModule.Domain.Entitys
{
    /// <summary>
    /// AGV 事件码描述配置表
    /// </summary>
    public class RCS_AgvEventCodeDescription : Entity
    {
        [Key]
        public int EventCode { get; set; }

        [MaxLength(500)]
        public string Description { get; set; } = string.Empty;

        public override object[] GetKeys()
        {
            return new object[] { EventCode };
        }
    }
}
