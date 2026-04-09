using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Service
{
    public class AandMovementStationSetting
    {
        /// <summary>
        /// 工位
        /// </summary>
        public string Node { get; set; }

        /// <summary>
        /// 工位备注
        /// </summary>
        public string NodeRemark { get; set; }

        /// <summary>
        /// 0没车，1有车
        /// </summary>
        public int HaveCar { get; set; }

        /// <summary>
        /// 工位排序，任务用
        /// </summary>
        public int Sort { get; set; }

        /// <summary>
        /// 信号状态，用来区分是否上位机需要是否存在叫车信号
        /// </summary>
        public int SignalStatus { get; set; }


        /// <summary>
        /// 地图同步ID
        /// </summary>
        public int SyncId { get; set; }
    }
}
