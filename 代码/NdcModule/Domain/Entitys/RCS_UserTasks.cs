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
    public class RCS_UserTasks:Entity
    {
        public int ID { get; set; }

        /// <summary>
        /// 任务状态
        /// </summary>
        public TaskStatuEnum taskStatus { get; set; }

        /// <summary>
        /// 更新时间
        /// </summary>
        public DateTime? executedTime { get; set; }


        /// <summary>
        /// 设备管理器任务ID
        /// </summary>
        public string? runTaskId { get; set; }

        /// <summary>
        /// 开始时间
        /// </summary>
        public DateTime? startTime { get; set; }

        /// <summary>
        /// 是否要执行
        /// </summary>
        public bool executed { get; set; }

        /// <summary>
        /// 创建时间
        /// </summary>
        public DateTime? creatTime { get; set; }

        /// <summary>
        /// 结束时间
        /// </summary>
        public DateTime? endTime { get; set; }


        /// <summary>
        /// 请求编号
        /// </summary>
        public string? requestCode { get; set; }


        /// <summary>
        /// 任务编号
        /// </summary>
        public string? taskCode {  get; set; }


        /// <summary>
        /// 任务类型
        /// </summary>
        public TaskTypeEnum taskType { get; set; }

        /// <summary>
        /// 优先级
        /// </summary>
        public int? priority { get; set; }


        /// <summary>
        /// 执行任务的agv
        /// </summary>
        public string? robotCode { get; set; } = "0";

        /// <summary>
        /// 起点
        /// </summary>
        public string? sourcePosition { get; set; }

        /// <summary>
        /// 目标点
        /// </summary>
        public string? targetPosition { get; set; }




        /// <summary>
        /// 任务组号（用于分组任务）
        /// </summary>
        public string? taskGroupNo { get; set; }

        /// <summary>
        /// 栈板号
        /// </summary>
        public string? palletNo { get; set; }

        /// <summary>
        /// 重量
        /// </summary>
        public int? weight { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        public string? remarks { get; set; }

        public bool IsCancelled { get; set; }

        /// <summary>
        /// 用户设定优先级 (顶层)
        /// </summary>
        public int userPriority { get; set; }



        public override object[] GetKeys()
        {
            return new object[] { ID };
        }

    }


    public enum TaskType
    {
        /// <summary>
        /// Server Pack 入库
        /// </summary>
        ServerPackInbound,

        /// <summary>
        /// DCI 入库
        /// </summary>
        DCIInbound,

        /// <summary>
        /// DCI 满栈板
        /// </summary>
        DCIFullStack,

        /// <summary>
        /// DCI 物料短缺
        /// </summary>
        DCIMaterialShortage
    }

}
