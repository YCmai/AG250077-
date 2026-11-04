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
        private readonly IRepository<RCS_AgvEventCodeDescription> _agvEventCodeDescription;

        public GetAgvErrWorker(DbManager DbManager, IRepository<CoupEventLog> coupEventLog, ILogger<GetAgvErrWorker> logger,
            IRepository<RCS_UserTasks> userTasks, IRepository<RCS_WmsInteraction> wmsInteraction,
            IRepository<RCS_AgvEventCodeDescription> agvEventCodeDescription) : base(1)
        {
          
            _logger = logger;
            _DbManager= DbManager;
            _coupEventLog = coupEventLog;
            _userTasks = userTasks;
            _wmsInteraction = wmsInteraction;
            _agvEventCodeDescription = agvEventCodeDescription;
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
               // _logger.LogError($"GetAgvErrWorker异常信息: {ex.Message}");
            }
        }



        private async Task Update()
        {
            // 调用 _DbManager 的 GetAllAsync 方法获取 EventLog 表所有数据
            var eventLogs = await _DbManager.GetAllAsync();

            // CoupEventLog 作为每台 AGV 的最新故障状态缓存，同一车号只保留 Count 最大的一条。
            var coupEventLogs = await _coupEventLog.GetListAsync();
            var eventCodeDescriptions = await GetEventCodeDescriptions();
            var configuredEventCodes = eventCodeDescriptions.Keys.ToHashSet();

            foreach (var group in coupEventLogs.GroupBy(x => x.Parameter2).ToList())
            {
                var latestLog = group.OrderByDescending(x => x.Count).First();
                var oldLogs = group.Where(x => x.Id != latestLog.Id).ToList();
                foreach (var oldLog in oldLogs)
                {
                    await _coupEventLog.DeleteAsync(oldLog);
                    coupEventLogs.Remove(oldLog);
                }
            }

            var cachedLogsByAgv = coupEventLogs
                .GroupBy(x => x.Parameter2)
                .ToDictionary(x => x.Key, x => x.OrderByDescending(d => d.Count).First());

            var orderbyEvent = eventLogs
                .Where(x => (x.Parameter3 == 1 || x.Parameter3 == 2) &&
                            IsAgvExceptionEventCode(x.EventCode, configuredEventCodes) &&
                            (!cachedLogsByAgv.TryGetValue(x.Parameter2, out var cachedLog) || x.Counter > cachedLog.Count))
                .OrderBy(x => x.Counter)
                .ToList();

            // 遍历 eventLogs 列表并同步到 coupEventLogs
            foreach (var eventLog in orderbyEvent)
            {
                eventCodeDescriptions.TryGetValue(eventLog.EventCode.ToString(), out string? description);
                var eventString = !string.IsNullOrWhiteSpace(description) ? description : eventLog.EventString;
                cachedLogsByAgv.TryGetValue(eventLog.Parameter2, out var existingLog);

                if (existingLog != null && eventLog.Counter <= existingLog.Count)
                {
                    continue;
                }

                if (eventLog.Parameter3 == 2)
                {
                    if (existingLog == null)
                    {
                        var recoveredEventLog = BuildCoupEventLog(eventLog, eventString, true);

                        await _coupEventLog.InsertAsync(recoveredEventLog);
                        coupEventLogs.Add(recoveredEventLog);
                        cachedLogsByAgv[eventLog.Parameter2] = recoveredEventLog;
                        _logger.LogInformation($"AGV {eventLog.Parameter2} 故障恢复，已新增恢复状态记录: {recoveredEventLog.EventString}");

                        continue;
                    }

                    existingLog.Count = eventLog.Counter;
                    existingLog.EventCode = eventLog.EventCode;
                    existingLog.Parameter1 = eventLog.Parameter1;
                    existingLog.Parameter3 = eventLog.Parameter3;
                    existingLog.EventString = BuildRecoveryEventString(description, existingLog.EventString ?? eventLog.EventString);
                    existingLog.Excute = true;
                    existingLog.ExcuteTime = eventLog.EventTime;

                    await _coupEventLog.UpdateAsync(existingLog);
                    cachedLogsByAgv[eventLog.Parameter2] = existingLog;
                    _logger.LogInformation($"AGV {eventLog.Parameter2} 故障恢复，已更新恢复状态: {existingLog.EventString}");
                    continue;
                }

                if (existingLog != null)
                {
                    await _coupEventLog.DeleteAsync(existingLog);
                    coupEventLogs.Remove(existingLog);
                }

                var coupEventLog = BuildCoupEventLog(eventLog, eventString, false);

                await _coupEventLog.InsertAsync(coupEventLog);
                coupEventLogs.Add(coupEventLog);
                cachedLogsByAgv[eventLog.Parameter2] = coupEventLog;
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

                    string requestId = $"REQ{DateTime.Now:yyyyMMddHHmmss}{Guid.NewGuid():N}".Substring(0, 32);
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

        private CoupEventLog BuildCoupEventLog(EventLog eventLog, string? eventString, bool excute)
        {
            return new CoupEventLog
            {
                EventCode = eventLog.EventCode,
                Parameter1 = eventLog.Parameter1,
                Parameter2 = eventLog.Parameter2,
                Parameter3 = eventLog.Parameter3,
                EventString = eventString,
                EventTime = eventLog.EventTime,
                Excute = excute,
                ExcuteTime = excute ? eventLog.EventTime : null,
                Count = eventLog.Counter
            };
        }

        private string BuildRecoveryEventString(string? description, string? originalEventString)
        {
            var eventText = !string.IsNullOrWhiteSpace(description) ? description : originalEventString;
            return string.IsNullOrWhiteSpace(eventText) ? "Normal" : eventText;
        }

        private async Task<Dictionary<string, string>> GetEventCodeDescriptions()
        {
            var descriptions = await _agvEventCodeDescription.GetListAsync();

            return descriptions
                .Where(x => !string.IsNullOrWhiteSpace(x.Description))
                .GroupBy(x => x.EventCode.ToString())
                .ToDictionary(x => x.Key, x => x.First().Description);
        }

        private bool IsAgvExceptionEventCode(int eventCode, HashSet<string> configuredEventCodes)
        {
            if (configuredEventCodes.Count > 0)
            {
                return configuredEventCodes.Contains(eventCode.ToString());
            }

            return eventCode >= 31001 && eventCode <= 31045;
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
