using AciModule.Domain.Entitys;
using AciModule.Domain.Shared;
using AciModule.Domain.Worker;
using Spark.Domain.Entitys;
using Newtonsoft.Json;
using Quartz;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Repositories;
using Microsoft.Extensions.Logging;
using Spark.Application;
using Spark.Service;
using Microsoft.Extensions.Configuration;
using System.Security.Policy;
using System.Diagnostics;
using static AciModule.Domain.Entitys.RCS_UserTasks;

namespace Spark.Domain.Worker
{
    public class GetAgvErrWorker : RepeatBackgroundWorkerBase, ITransientDependency
    {
      
        private readonly ILogger<GetAgvErrWorker> _logger;
        
        private readonly IRepository<CoupEventLog> _coupEventLog;
        
        private static DbManager _DbManager;
        private readonly IRepository<RCS_UserTasks> _userTasks;
        private readonly IRepository<RCS_WmsInteraction> _wmsInteraction;

        public GetAgvErrWorker(DbManager DbManager, IRepository<CoupEventLog> coupEventLog, ILogger<GetAgvErrWorker> logger,
            IRepository<RCS_UserTasks> userTasks, IRepository<RCS_WmsInteraction> wmsInteraction) : base(1)
        {
          
            _logger = logger;
            _DbManager= DbManager;
            _coupEventLog = coupEventLog;
            _userTasks = userTasks;
            _wmsInteraction = wmsInteraction;
        }
        public override async Task Execute(IJobExecutionContext context)
        {
            try
            {
               await Update();

              // await Send();
            }
            catch (Exception ex)
            {
                _logger.LogError($"GetAgvErrWorker异常信息: {ex.Message}");
            }
        }



        private async Task Update()
        {
            // 获取当前时间，并计算5分钟前的时间点
            var currentTime = DateTime.Now;
            var timeThreshold = currentTime.AddMinutes(-3);

            // 调用 _DbManager 的 GetAllAsync 方法获取 EventLog 表所有数据
            var eventLogs = await _DbManager.GetAllAsync();

            // 获取 CoupEventLog 表的所有数据
            var coupEventLogs = await _coupEventLog.GetListAsync();

            // 预先定义EventCode与描述的映射关系
            var eventCodeDescriptions = new Dictionary<int, string>
        {
                { 31001, "CVC600 controller failure" },
                { 31002, "DCD steering drive failure" },
                { 31003, "ACD or ACS traction drive failure" },
                { 31004, "Extended IO module failure" },
                { 31005, "LS2000 navigation scanner failure" },
                { 31006, "Lifting system failure" },
                { 31007, "Charging timeout" },
                { 31008, "Ultra low battery" },
                { 31016, "AGV positioning failed" },
                { 31023, "Emergency stop button pressed" },
                { 31024, "Stop button pressed" },
                { 31025, "AGV out of safe area" },
                { 31026, "AGV is in local mode risk of collision" },
                { 31027, "No cargo detected during pick-up" },
                { 31028, "Cargo already detected on vehicle before pick-up" },
                { 31030, "No cargo detected on vehicle during unloading" },
                { 31032, "Obstacle in front" },
                { 31033, "Obstacle behind" },
                { 31034, "Safety edge triggered" },
                { 31035, "Obstacle detected at fork tips" },
                { 31036, "Obstacle near LS2000" },
                { 31037, "Safety device deactivated" },
                { 31038, "AGV traffic controlled" },
                { 31040, "Car wash" },
                { 31041, "Oblique scanner detected obstacle" }
            };

            var orderbyEvent = eventLogs.Where(x => x.EventCode >= 31001 && x.EventCode <= 31045 && x.EventTime >= timeThreshold).ToList();

            // 遍历 eventLogs 列表并同步到 coupEventLogs
            foreach (var eventLog in orderbyEvent)
            {
                
                    // 检查 coupEventLogs 是否已经存在相同 Count 值的数据
                    var existingLog = coupEventLogs.FirstOrDefault(c => c.Count == eventLog.Counter);

                // 如果不存在则插入新数据
                if (existingLog == null)
                {
                    // 根据 EventCode 设置对应的描述
                    eventCodeDescriptions.TryGetValue(eventLog.EventCode, out string description);
                        if (description != null)
                        {
                            eventLog.EventString = description;
                        }

                        var coupEventLog = new CoupEventLog
                        {
                            EventCode = eventLog.EventCode,
                            Parameter1 = eventLog.Parameter1,
                            Parameter2 = eventLog.Parameter2,
                            Parameter3 = eventLog.Parameter3,
                            EventString = eventLog.EventString,
                            EventTime = eventLog.EventTime,
                            Excute = false, // 默认值为 false
                            Count = eventLog.Counter // 使用 Counter 字段作为 Count 字段值
                        };

                        // 插入新数据到 CoupEventLog 表
                        await _coupEventLog.InsertAsync(coupEventLog);
                        _logger.LogError($"插入异常数据: {coupEventLog.EventString}");

                        // 查找usertask执行中的任务，找出该设备号是否有在执行中的任务
                        var robotCodeStr = eventLog.Parameter2.ToString();
                        var executingTasks = await _userTasks.GetListAsync(x => x.robotCode == robotCodeStr && x.taskStatus > TaskStatuEnum.None && x.taskStatus < TaskStatuEnum.TaskFinish && !x.IsCancelled);
                        
                        // 筛选出任务开始时间在异常时间之前（或者创建时间在异常时间之前）的任务
                        var activeTask = executingTasks
                            .Where(x => (x.startTime.HasValue && x.startTime.Value <= eventLog.EventTime) || 
                                        (!x.startTime.HasValue && x.creatTime.HasValue && x.creatTime.Value <= eventLog.EventTime))
                            .OrderByDescending(x => x.ID)
                            .FirstOrDefault();

                        if (activeTask != null)
                        {
                            string interactionRemarks = description ?? "AGV Exception";

                            // 防呆：避免重复插入相同任务的异常交互记录
                            var existingInteraction = await _wmsInteraction.FirstOrDefaultAsync(x =>
                                x.InteractionType == 4 &&
                                x.TaskNo == activeTask.requestCode &&
                                x.Remarks == interactionRemarks);

                            if (existingInteraction != null)
                            {
                                _logger.LogError($"[WMS交互-防呆] 任务 {activeTask.requestCode} 的异常记录已存在（RequestId={existingInteraction.RequestId}），跳过重复插入");
                                continue;
                            }

                            string requestId = $"REQ{DateTime.Now:yyyyMMddHHmmss}{new Random().Next(1000, 9999)}";
                            var interaction = new RCS_WmsInteraction
                            {
                                InteractionType = 4, // 表示异常推送
                                RequestId = requestId,
                                SegmentNo = FormatLocationNo(activeTask.sourcePosition),
                                LocationNo = FormatLocationNo(activeTask.targetPosition),
                                PalletNo = activeTask.palletNo,
                                Weight = activeTask.weight,
                                TaskNo = activeTask.requestCode,
                                TaskType = GetTaskDetail(activeTask),
                                Status = 0,
                                CreateTime = DateTime.Now,
                                Remarks = interactionRemarks
                            };

                            await _wmsInteraction.InsertAsync(interaction);
                            _logger.LogError($"检测到AGV {robotCodeStr} 在执行任务 {activeTask.requestCode} 时发生异常，已写入WMS交互表: {interaction.Remarks}");
                        }
                }

            }
        }


      

        private string GetTaskDetail(RCS_UserTasks task)
        {
            if (string.IsNullOrEmpty(task.remarks))
                return "未知";

            string remarks = task.remarks;

            if (remarks.Contains("出库"))
            {
                if (remarks.Contains("Server Pack"))
                    return "Server Pack 出库";
                else if (remarks.Contains("DCI"))
                    return "DCI 出库";
                else
                    return "出库";
            }

            if (remarks.Contains("Server Pack"))
                return "Server Pack 入库";
            else if (remarks.Contains("DCI"))
                return "DCI 入库";

            return remarks.Split('-')[0].Trim();
        }

        private string FormatLocationNo(string locationNo)
        {
            if (string.IsNullOrEmpty(locationNo)) return locationNo;
            if (locationNo.StartsWith("M") && locationNo.Length >= 4)
            {
                string numberStr = locationNo.Substring(1);
                if (int.TryParse(numberStr, out int number))
                {
                    return number.ToString();
                }
            }
            return locationNo;
        }
    }
}
