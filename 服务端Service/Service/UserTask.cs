using System;
using System.Collections.Generic;
using System.Linq;
using System.Web;

namespace Service
{
    public class UserTask
    {

        public int ID { get; set; }
        /// <summary>
        /// 设备ID
        /// </summary>
        public int DeviceId { get; set; }
        /// <summary>
        /// 取货点
        /// </summary>
        public string DemandCode { get; set; }
        /// <summary>
        /// 卸货点
        /// </summary>
        public string PlaceCode1 { get; set; }

        public string PlaceCode2 { get; set; }

        public string PlaceCode3 { get; set; }

        /// <summary>
        /// 用户查询绑定的任务ID
        /// </summary>
        public int TaskId { get; set; }

        /// <summary>
        /// 任务状态
        /// </summary>
        public EAppTaskStatus TaskStatus { get; set; }

        /// <summary>
        /// 更新时间
        /// </summary>
        public DateTime? ExecutedTime { get; set; }


        /// <summary>
        /// 设备管理器任务ID
        /// </summary>
        public string RunTaskId { get; set; }

        /// <summary>
        /// 开始时间
        /// </summary>
        public DateTime? StartTime { get; set; }

        /// <summary>
        /// 是否要执行
        /// </summary>
        public bool Executed { get; set; }

        /// <summary>
        /// 创建时间
        /// </summary>
        public DateTime? CreatDateTime { get; set; }

        /// <summary>
        /// 结束时间
        /// </summary>
        public DateTime? EndTime { get; set; }


        /// <summary>
        /// 任务编号
        /// </summary>
        public string OrderCode { get; set; }

     
        public int OrderType { get; set; }
    }


    public enum EAppTaskStatus
    {
        等待中 = 1,
        工作中 = 2,
        已完成 = 4,
        已取消 = 8
    }


    public enum EDeviceMode
    {
        /// <summary>
        /// 认为设备不再场景中，不对设备做任何处理
        /// </summary>
        Ignore,
        /// <summary>
        /// Agv正在初始化
        /// </summary>
        Inial,
        /// <summary>
        /// Agv是调试模式，不属于调度管
        /// </summary>
        Debug,
        /// <summary>
        /// Agv发生设备异常
        /// </summary>
        DeviceErr,
        /// <summary>
        /// Agv正处于手动状态
        /// </summary>
        Manual,
        //Auto,
        /// <summary>
        /// Agv处于自动状态，但发生异常(ErrInfo中有等级为Err信息）
        /// </summary>
        Auto_Err,
        /// <summary>
        /// Agv处于自动状态，并在执行任务
        /// </summary>
        Auto_Work,
        /// <summary>
        /// Agv处于自动状态，待机（待机可以接受新操作，但不一定能接新任务）；这个表示agv没有异常，agv路径和操作都已经执行完。
        /// </summary>
        Auto_Standby,
    }
}