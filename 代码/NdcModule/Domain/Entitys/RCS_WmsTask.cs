using AciModule.Domain.Shared;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Volo.Abp.Domain.Entities;

namespace AciModule.Domain.Entitys
{
    public class RCS_WmsTask : Entity
    {
        public int ID { get; set; }

        /// <summary>
        /// 唯一请求号
        /// </summary>
        public string RequestId { get; set; }

        /// <summary>
        /// 任务号
        /// </summary>
        public string TaskNo { get; set; }

        /// <summary>
        /// 起点位置号
        /// </summary>
        public string FromLocation { get; set; }

        /// <summary>
        /// 终点位置号
        /// </summary>
        public string ToLocation { get; set; }

        /// <summary>
        /// 栈板号
        /// </summary>
        public string PalletNo { get; set; }

        /// <summary>
        /// 是否为取消任务
        /// </summary>
        public bool IsCancel { get; set; }

        /// <summary>
        /// 处理状态 (0=待处理, 1=处理中, 2=已完成, 3=失败)
        /// </summary>
        public int ProcessStatus { get; set; } = 0;

        /// <summary>
        /// 关联的用户任务ID
        /// </summary>
        public int? RelatedUserTaskId { get; set; }

        /// <summary>
        /// 创建时间
        /// </summary>
        public DateTime CreateTime { get; set; }

        /// <summary>
        /// 最后更新时间
        /// </summary>
        public DateTime? LastUpdateTime { get; set; }

        /// <summary>
        /// 处理消息
        /// </summary>
        public string Message { get; set; }


        public int Priority { get; set; }




        public override object[] GetKeys()
        {
            return new object[] { ID };
        }
    }
}
