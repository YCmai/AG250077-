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
using WMS.LineCallInputModule.Domain;
using Volo.Abp.Uow;
using static AciModule.Domain.Entitys.RCS_UserTasks;
using Microsoft.CodeAnalysis;
using System.Net.Http;
using Microsoft.Extensions.Configuration;
using NPOI.OpenXmlFormats.Spreadsheet;

namespace Spark.Domain.Worker
{
    /// <summary>
    /// 中间表数据
    /// </summary>
    public class RCS_WmsTaskWorker : RepeatBackgroundWorkerBase, ITransientDependency
    {
        private readonly IRepository<NdcTask_Moves, Guid> _ndcTaskRepos;
        private readonly IRepository<RCS_WmsTask> _wmmTasks;
        private readonly IRepository<RCS_UserTasks> _userTasks;
        private readonly IRepository<RCS_Locations> _locations;
        private readonly IRepository<RCS_ApiTask> _apiTask;
        private readonly IRepository<RCS_IOAGV_Tasks> _rcs_IOAGV_Tasks;
        private readonly IRepository<RCS_WmsInteraction> _wmsInteraction;
        private readonly IRepository<RollerStatus> _rollerStatus;
        private readonly IRepository<PlcCommandQueue> _plcCommandQueue;
        private static LoggerManager _loggerManager;
        private readonly IConfiguration _configuration;

        public RCS_WmsTaskWorker(
            IRepository<NdcTask_Moves, Guid> ndcTaskRepos, 
            IRepository<RCS_IOAGV_Tasks> rcs_IOAGV_Tasks, 
            LoggerManager loggerManager, 
            IRepository<RCS_UserTasks> userTasks, 
            IRepository<RCS_Locations> locations, 
            IRepository<RCS_ApiTask> apiTask, 
            IRepository<RCS_WmsTask> wmmTasks, 
            IRepository<RCS_WmsInteraction> wmsInteraction,
            IRepository<RollerStatus> rollerStatus,
            IRepository<PlcCommandQueue> plcCommandQueue,
            IConfiguration configuration) : base(1)
        {
            _ndcTaskRepos = ndcTaskRepos ?? throw new ArgumentNullException(nameof(ndcTaskRepos));
            _wmmTasks = wmmTasks ?? throw new ArgumentNullException(nameof(wmmTasks));
            _apiTask = apiTask ?? throw new ArgumentNullException(nameof(apiTask));
            _loggerManager = loggerManager ?? throw new ArgumentNullException(nameof(loggerManager));
            _userTasks = userTasks;
            _locations = locations;
            _rcs_IOAGV_Tasks = rcs_IOAGV_Tasks;
            _wmsInteraction = wmsInteraction ?? throw new ArgumentNullException(nameof(wmsInteraction));
            _rollerStatus = rollerStatus ?? throw new ArgumentNullException(nameof(rollerStatus));
            _plcCommandQueue = plcCommandQueue ?? throw new ArgumentNullException(nameof(plcCommandQueue));
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        }

        [UnitOfWork]
        public override async Task Execute(IJobExecutionContext context)
        {

            await SafeExecute(CreateNewTasks, nameof(CreateNewTasks));

            await SafeExecute(UpdateWmsTasks, nameof(UpdateWmsTasks));

            await SafeExecute(CancleTaslk, nameof(CancleTaslk));
        }


        /// <summary>
        /// 封装任务执行方法，确保每个方法报错后不影响其他方法执行
        /// </summary>
        private async Task SafeExecute(Func<Task> taskFunc, string taskName)
        {
            try
            {
                await taskFunc();
            }
            catch (Exception ex)
            {
                await _loggerManager.LogAndLogError($"{taskName} 执行时发生异常: {ex.Message}");
            }
        }



        private async Task CancleTaslk()
        {
            var cancelTasks = await _userTasks.GetListAsync(x => x.taskStatus < TaskStatuEnum.TaskFinish && x.IsCancelled);

            foreach (var cancelTask in cancelTasks)
            {
                // 如果是分组任务，需要级联取消同组的未执行任务
                if (!string.IsNullOrEmpty(cancelTask.taskGroupNo))
                {
                    await CancelGroupTasks(cancelTask);
                }
                else
                {
                    // 单一任务的取消逻辑
                    await CancelSingleTask(cancelTask);
                }
            }

        }

        /// <summary>
        /// 取消分组任务及其同组的未执行任务
        /// </summary>
        private async Task CancelGroupTasks(RCS_UserTasks cancelTask)
        {
            try
            {
                // 获取该任务组的所有任务
                var groupTasks = await _userTasks.GetListAsync(x => x.taskGroupNo == cancelTask.taskGroupNo);

                // 取消该任务组中所有未完成的任务
                foreach (var groupTask in groupTasks)
                {
                    if (groupTask.taskStatus >= TaskStatuEnum.TaskFinish)
                    {
                        // 已完成或已取消的任务，跳过
                        continue;
                    }

                    // 处理 NDC 任务
                    var ndcTask = await _ndcTaskRepos.FindAsync(x => x.SchedulTaskNo == $"{groupTask.requestCode}_{groupTask.ID}");
                    if (ndcTask!=null)
                    {
                        if (ndcTask.TaskStatus == TaskStatuEnum.None || ndcTask.TaskStatus == TaskStatuEnum.CarWash)
                        {
                            ndcTask.SetStatus(TaskStatuEnum.Canceled);
                            await _ndcTaskRepos.UpdateAsync(ndcTask);
                        }
                        else
                        {
                            if (!ndcTask.CancelTask)
                            {
                                ndcTask.CancelTask = true;
                                await _ndcTaskRepos.UpdateAsync(ndcTask);
                            }
                        }
                    }

                    // 更新用户任务状态
                    groupTask.taskStatus = TaskStatuEnum.Canceled;
                    groupTask.IsCancelled = true;
                    await _userTasks.UpdateAsync(groupTask);

                    // 解锁储位
                    await UnlockTaskLocations(groupTask);

                    await _loggerManager.LogAndLogCritical(
                        $"[分组任务取消] 任务组 {cancelTask.taskGroupNo} 中的任务 {groupTask.requestCode} 已取消并解锁");
                }
                
                // 进行任务组取消上报
                await CreateWmsInteraction(cancelTask, 3, 3);
                await _loggerManager.LogAndLogCritical(
                    $"[任务组状态上报] 任务组 {cancelTask.taskGroupNo} 任务取消");

                await _loggerManager.LogAndLogCritical(
                    $"[分组任务取消] 任务组 {cancelTask.taskGroupNo} 的所有未完成任务已取消");
            }
            catch (Exception ex)
            {
                await _loggerManager.LogAndLogError($"取消分组任务 {cancelTask.taskGroupNo} 失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 取消单一任务
        /// </summary>
        private async Task CancelSingleTask(RCS_UserTasks cancelTask)
        {
            try
            {
                var ndcTask = await _ndcTaskRepos.FindAsync(x => x.SchedulTaskNo == $"{cancelTask.requestCode}_{cancelTask.ID}");

                if (ndcTask != null)
                {
                    // 要把储位的分配状态也去掉
                    if (ndcTask.TaskStatus == TaskStatuEnum.None || ndcTask.TaskStatus == TaskStatuEnum.CarWash)
                    {
                        ndcTask.SetStatus(TaskStatuEnum.Canceled);
                        await _ndcTaskRepos.UpdateAsync(ndcTask);
                    }
                    else
                    {
                        if (!ndcTask.CancelTask)
                        {
                            ndcTask.CancelTask = true;
                            await _ndcTaskRepos.UpdateAsync(ndcTask);
                        }
                    }
                }
                else
                {
                    cancelTask.taskStatus = TaskStatuEnum.Canceled;
                    await _userTasks.UpdateAsync(cancelTask);
                    // 解锁储位
                    await UnlockTaskLocations(cancelTask);
                }

                await _loggerManager.LogAndLogCritical(
                    $"[单一任务取消] 任务 {cancelTask.requestCode} 已取消并解锁");
                    
                // 进行单一下拉上报
                await CreateWmsInteraction(cancelTask, 3, 3);
                await _loggerManager.LogAndLogCritical(
                    $"[任务状态上报] 任务 {cancelTask.requestCode} 任务取消");
            }
            catch (Exception ex)
            {
                await _loggerManager.LogAndLogError($"取消单一任务 {cancelTask.requestCode} 失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 更新任务状态
        /// </summary>
        /// <returns></returns>
        private async Task UpdateWmsTasks()
        {
            // 获取未完成的任务
            var taskStatusesToExclude = new List<TaskStatuEnum> { TaskStatuEnum.Canceled, TaskStatuEnum.TaskFinish };
            var tasksToUpdate = await _userTasks.GetListAsync(i => !taskStatusesToExclude.Contains(i.taskStatus));
            
            // 按照 ID 去重，防止数据处理冲突
            tasksToUpdate = tasksToUpdate.GroupBy(x => x.ID).Select(x => x.First()).ToList();

            var taskCodesToUpdate = tasksToUpdate.Select(i => $"{i.requestCode}_{i.ID}").Distinct();

            // 获取对应的 NDC 任务
            var ndcTasks = await _ndcTaskRepos.GetListAsync(x => taskCodesToUpdate.Contains(x.SchedulTaskNo));

            foreach (var userTask in tasksToUpdate)
            {
                var ndcTask = ndcTasks.FirstOrDefault(x => x.SchedulTaskNo == $"{userTask.requestCode}_{userTask.ID}");
                if (ndcTask == null || ndcTask.TaskStatus == userTask.taskStatus) continue;

                // 保存旧状态用于判断
                var oldStatus = userTask.taskStatus;

                // 更新任务状态
                userTask.taskStatus = ndcTask.TaskStatus;
                userTask.robotCode = ndcTask.AgvId.ToString();

                // 处理任务状态上报-全部任务都要上传
                //if (userTask.taskType == TaskTypeEnum.In || userTask.taskType == TaskTypeEnum.Out)
                //{
                    await HandleTaskStatusReport(userTask, oldStatus, ndcTask.TaskStatus);
                //}

                // 处理储位状态，如果是完成的任务，这里如果是出库任务，会发送目标段给滚筒的。
                if (ndcTask.TaskStatus == TaskStatuEnum.TaskFinish)
                {
                    await HandleTaskFinish(userTask);
                }
                else if (ndcTask.TaskStatus == TaskStatuEnum.Canceled || ndcTask.TaskStatus == TaskStatuEnum.RedirectRequest)
                {
                    await CreateWmsInteraction(userTask, 3, 3);
                    await _loggerManager.LogAndLogCritical(
                        $"[任务状态上报] 任务 {userTask.requestCode} 任务取消");
                    await HandleTaskCancel(userTask);
                }

                // 更新用户任务
                await _userTasks.UpdateAsync(userTask);

                await _loggerManager.LogAndLogCritical(
                    $"更新任务 {userTask.requestCode} 状态为 {userTask.taskStatus}，" +
                    $"任务类型：{userTask.taskType}，" +
                    $"起点：{userTask.sourcePosition}，" +
                    $"终点：{userTask.targetPosition}");
            }
        }

        /// <summary>
        /// 处理任务状态上报
        /// 分组任务：到达取货完成(PickDown)或任务完成(TaskFinish)时上报
        /// </summary>
        private async Task HandleTaskStatusReport(RCS_UserTasks userTask, TaskStatuEnum oldStatus, TaskStatuEnum newStatus)
        {
            try
            {
                // 如果状态没有变化，跳过
                if (oldStatus == newStatus) return;

                //if (userTask.taskType== TaskTypeEnum.ParentPallet && string.IsNullOrEmpty(userTask.taskGroupNo))
                //{
                //    return;
                //}

                // 判断是否是分组任务
                //if (string.IsNullOrEmpty(userTask.taskGroupNo)) return;


                //string statusDesc = "";

                // 取货完成状态：旧状态还没到 PickDown，新状态已经 >= PickDown，说明跨越了取货完成
                if (oldStatus < TaskStatuEnum.PickDown && newStatus >= TaskStatuEnum.PickDown)
                {
                    await CreateWmsInteraction(userTask, 3, 1);
                    await _loggerManager.LogAndLogCritical(
                        $"[任务状态上报] 任务 {userTask.requestCode} 取货完成");
                }

                // 卸货完成状态：旧状态还没到 UnloadDown，新状态已经 >= UnloadDown，说明跨越了卸货完成
                if (oldStatus < TaskStatuEnum.UnloadDown && newStatus >= TaskStatuEnum.UnloadDown)
                {
                    await CreateWmsInteraction(userTask, 3, 2);
                    await _loggerManager.LogAndLogCritical(
                        $"[任务状态上报] 任务 {userTask.requestCode} 卸货完成");
                }

               
            }
            catch (Exception ex)
            {
                await _loggerManager.LogAndLogError($"处理任务状态上报失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 创建 WMS 交互记录
        /// </summary>
        /// <param name="userTask">用户任务</param>
        /// <param name="interactionType">交互类型（1=请求分配储位, 3=任务状态报告, 5=任务完成通知）</param>
        /// <param name="remarks">备注</param>
        private async Task CreateWmsInteraction(RCS_UserTasks userTask, int interactionType, int remarks)
        {
            if (userTask.requestCode.Contains("test"))
            {
                return;
            }

            try
            {
                // 构建 Remarks：状态,机器人编号
                string detailedRemarks = $"{remarks},{userTask.robotCode ?? ""}";

                // 防重复插入：检查是否已存在相同的 TaskNo 和 Remarks
                var existingInteraction = await _wmsInteraction.FirstOrDefaultAsync(x =>
                    x.TaskNo == userTask.requestCode &&
                    x.Remarks == detailedRemarks);

                if (existingInteraction != null)
                {
                    await _loggerManager.LogAndLogCritical(
                        $"[WMS交互-防呆] 任务 {userTask.requestCode} 的记录已存在（RequestId={existingInteraction.RequestId}），跳过重复插入");
                    return;
                }

                // 确定 SegmentNo：如果是分组任务的第二条，使用第一条任务的 sourcePosition
                string segmentNo = userTask.sourcePosition;
                // 确定 LocationNo
                string locationNo = userTask.sourcePosition;

                // 判断是否是分组任务
                if (!string.IsNullOrEmpty(userTask.taskGroupNo))
                {
                    // 如果是分组第二条，使用第一条任务的段口口号
                    if (userTask.priority == 2)
                    {
                        var firstTask = await _userTasks.FirstOrDefaultAsync(x => x.taskGroupNo == userTask.taskGroupNo && x.priority == 1);
                        if (firstTask != null)
                        {
                            segmentNo = firstTask.sourcePosition;
                        }
                    }

                    // 取货完成 (1) 或者 任务取消 (3)，上传的储位是当前任务的起点
                    if (remarks == 1 || remarks == 3)
                    {
                        locationNo = userTask.sourcePosition;
                    }
                    // 卸货完成 (2)，上传的储位是当前任务的终点
                    else if (remarks == 2)
                    {
                        locationNo = userTask.targetPosition;
                    }
                    else
                    {
                        // 兼容原有逻辑，未命中且为分组第二条任务时，默认使用目标位
                        if (userTask.priority == 2)
                        {
                            locationNo = userTask.targetPosition;
                        }
                    }

                    await _loggerManager.LogAndLogCritical(
                        $"[WMS交互] 任务 {userTask.requestCode} 是分组任务，上传状态(remarks={remarks})，SegmentNo使用: {segmentNo}，LocationNo使用: {locationNo}");
                }
                else
                {
                    if (remarks==2)
                    {
                        locationNo = userTask.targetPosition;
                    }
                }

                // 生成唯一的请求ID
                string requestId = $"REQ{DateTime.Now:yyyyMMddHHmmss}{new Random().Next(1000, 9999)}";

                // 创建交互记录
                var interaction = new RCS_WmsInteraction
                {
                    InteractionType = interactionType, // 使用传入的交互类型
                    RequestId = requestId,
                    SegmentNo = FormatLocationNo(segmentNo),
                    LocationNo = FormatLocationNo(locationNo),
                    PalletNo = userTask.palletNo,
                    Weight = userTask.weight,
                    TaskNo = userTask.taskCode,
                    TaskType = GetTaskDetail(userTask),  // 使用任务详细类型
                    Status = 0,  // 0=待处理
                    CreateTime = DateTime.Now,
                    Remarks = detailedRemarks,

                };

                await _wmsInteraction.InsertAsync(interaction);

                await _loggerManager.LogAndLogCritical(
                    $"[WMS交互] 创建交互记录：RequestId={requestId}, " +
                    $"Type={interactionType}, TaskNo={userTask.taskCode}, " +
                    $"SegmentNo={interaction.SegmentNo}, LocationNo={interaction.LocationNo}, PalletNo={userTask.palletNo ?? "无"}, " +
                    $"Remarks={detailedRemarks}");
            }
            catch (Exception ex)
            {
                await _loggerManager.LogAndLogError($"创建 WMS 交互记录失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 处理任务完成状态
        /// 
        /// 储位解锁规则：
        /// - 单一任务：完成时立即解锁源储位和目标储位
        /// - 分组任务：只有整个任务组都完成时，才解锁所有涉及的储位
        /// </summary>
        private async Task HandleTaskFinish(RCS_UserTasks userTask)
        {
            //// 判断是否是分组任务
            //if (!string.IsNullOrEmpty(userTask.taskGroupNo))
            //{
            //    await HandleGroupTaskFinish(userTask);
            //}
            //else
            //{
                await HandleSingleTaskFinish(userTask);
            //}

            // 处理出库任务的第二条完成：发送 PLC 目的段指令
            if ((userTask.taskType == TaskTypeEnum.Out) && !string.IsNullOrEmpty(userTask.taskGroupNo))
            {
                await HandleDciOutboundPlcCommand(userTask);
            }

            if ((userTask.taskType == TaskTypeEnum.ParentPallet) && !string.IsNullOrEmpty(userTask.taskGroupNo))
            {
                await CreatePlcSetDestinationCommand(userTask.requestCode, "M301", "M304");
            }

            await _loggerManager.LogAndLogCritical(
                $"[任务完成] {userTask.requestCode}，" +
                $"栈板 {userTask.palletNo ?? "无"} 已移动到 {userTask.targetPosition}，" +
                $"备注：{userTask.remarks ?? "无"}");
        }

        /// <summary>
        /// 处理单一任务完成：立即解锁源储位和目标储位
        /// </summary>
        private async Task HandleSingleTaskFinish(RCS_UserTasks userTask)
        {
            var sourceLocation = await _locations.FirstOrDefaultAsync(l => l.NodeRemark == userTask.sourcePosition);
            var targetLocation = await _locations.FirstOrDefaultAsync(l => l.NodeRemark == userTask.targetPosition);

            if (sourceLocation != null)
            {
                sourceLocation.Lock = false;
                if (userTask.taskType== TaskTypeEnum.ParentPallet && string.IsNullOrEmpty(userTask.taskGroupNo))
                {
                    sourceLocation.MaterialCode = null;
                }

                await _locations.UpdateAsync(sourceLocation);
            }

            if (targetLocation != null)
            {
                if (userTask.taskType == TaskTypeEnum.ParentPallet && string.IsNullOrEmpty(userTask.taskGroupNo))
                {
                    targetLocation.MaterialCode = "parent_pallet";
                }
                targetLocation.Lock = false;
                await _locations.UpdateAsync(targetLocation);
            }

        }

       

        /// <summary>
        /// 处理出库任务的 PLC 指令
        /// 当出库任务的第二条完成时，发送 PLC 设置目的段指令
        /// - DCI 出库：在 M401 设置目的段
        /// - ServerPack 出库：在 M202 设置目的段
        /// </summary>
        private async Task HandleDciOutboundPlcCommand(RCS_UserTasks userTask)
        {
            try
            {
                // 判断是否是分组任务的第二条
                if (string.IsNullOrEmpty(userTask.taskGroupNo)) return;

                // 只处理第二条任务 (priority == 2)
                if (userTask.priority != 2) return;

                var tar = await _wmmTasks.FirstOrDefaultAsync(x => x.RequestId == userTask.requestCode);

                // 从 Remarks 中提取 toLocation
                // 格式：出库任务从交接位XXX到出库线入口YYY,M401
                //if (string.IsNullOrEmpty(userTask.remarks)) return;

                //string[] remarksParts = userTask.remarks.Split(',');
                //if (remarksParts.Length < 2) return;

                if (tar==null)
                {
                    return;
                }

                string toLocation = tar.ToLocation;

                // 判断出库类型
                string outboundType = DetermineOutboundType(toLocation);

                if (outboundType == "DciOut")
                {
                    if (!string.IsNullOrEmpty(toLocation) && (toLocation == "M428" || toLocation == "M431" || toLocation == "M434"))
                    {
                        toLocation = "M407";
                    }
                   
                    // DCI 出库：固定在 M401 插入 PLC 指令
                    await CreatePlcSetDestinationCommand(userTask.requestCode, "M401", toLocation);

                    await _loggerManager.LogAndLogCritical(
                        $"[DCI出库-PLC指令] 任务 {userTask.requestCode} 完成，" +
                        $"在段口 M401 设置目的段为 {toLocation}");
                }
                else if (outboundType == "ServerPackOut")
                {
                    // ServerPack 出库：固定在 M201 插入 PLC 指令
                    await CreatePlcSetDestinationCommand(userTask.requestCode, "M201", toLocation);

                    await _loggerManager.LogAndLogCritical(
                        $"[ServerPack出库-PLC指令] 任务 {userTask.requestCode} 完成，" +
                        $"在段口 M202 设置目的段为 {toLocation}");
                }
            }
            catch (Exception ex)
            {
                await _loggerManager.LogAndLogError($"处理出库 PLC 指令失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 判断出库类型
        /// </summary>
        /// <param name="toLocation">目标位置</param>
        /// <returns>ServerPackOut 或 DciOut</returns>
        private string DetermineOutboundType(string toLocation)
        {
            // RACK 出库：M201/M202/M203
            if (toLocation.StartsWith("M2"))
            {
                return "ServerPackOut";
            }

            if (toLocation.StartsWith("M3"))
            {
                return "DciOutMb";
            }

            // DCI 出库：M401~M435
            if (toLocation.StartsWith("M4"))
            {
                // 提取数字部分
                //string numberPart = toLocation.Substring(2);
                //if (int.TryParse(numberPart, out int locationNumber))
                //{
                //    if (locationNumber >= 401 && locationNumber <= 435)
                //    {
                        return "DciOut";
                //    }
                //}
            }

            return "Unknown";
        }

        /// <summary>
        /// 创建 PLC 设置目的段指令
        /// </summary>
        /// <param name="taskNo">任务编号（用于防呆）</param>
        /// <param name="segmentNo">段口号（M401 或 M202）</param>
        /// <param name="destinationSegmentNo">目的段口号</param>
        private async Task CreatePlcSetDestinationCommand(string taskNo, string segmentNo, string destinationSegmentNo)
        {
            try
            {
                int commandCode = 0x07;  // 设置目的段命令

                // 防重复：检查是否已存在相同任务编号 + 命令码的指令
                var existingCommand = await _plcCommandQueue.FirstOrDefaultAsync(x =>
                    x.CommandCode == commandCode &&
                    x.Remarks != null && 
                    x.Remarks.Contains(taskNo));

                if (existingCommand != null)
                {
                    await _loggerManager.LogAndLogCritical(
                        $"[PLC指令-防呆] 任务 {taskNo} 的 PLC 指令（CommandCode={commandCode}）已存在（Id={existingCommand.Id}），跳过重复插入");
                    return;
                }

                // 创建 PLC 指令
                var plcCommand = new PlcCommandQueue
                {
                    RollerLineNo = "1",
                    RollerSegmentNo = segmentNo,
                    CommandCode = commandCode,
                    Param1 = segmentNo,
                    Param2 = destinationSegmentNo,
                    Status = "Pending",
                    CreateTime = DateTime.Now,
                    Remarks = $"设置目的段: {segmentNo} → {destinationSegmentNo}, 任务号: {taskNo}"
                };

                await _plcCommandQueue.InsertAsync(plcCommand);

                await _loggerManager.LogAndLogCritical(
                    $"[PLC指令] 创建设置目的段指令：段口={segmentNo}, 目的段={destinationSegmentNo}, 任务号={taskNo}, CommandCode=0x{commandCode:X2}");
            }
            catch (Exception ex)
            {
                await _loggerManager.LogAndLogError($"创建 PLC 设置目的段指令失败: {ex.Message}");
            }
        }


        /// <summary>
        /// 处理任务取消状态
        /// </summary>
        private async Task HandleTaskCancel(RCS_UserTasks userTask)
        {
            // 解锁任务相关的储位
            await UnlockTaskLocations(userTask);

            // 如果是分组任务，需要级联取消同组其余的未执行任务，并解锁对应储位
            if (!string.IsNullOrEmpty(userTask.taskGroupNo))
            {
                await CancelGroupTasks(userTask);
            }
        }

        /// <summary>
        /// 解锁任务相关的储位
        /// </summary>
        private async Task UnlockTaskLocations(RCS_UserTasks task)
        {
            // 获取源储位和目标储位
            var sourceLocation = await _locations.FirstOrDefaultAsync(l => l.NodeRemark == task.sourcePosition);
            var targetLocation = await _locations.FirstOrDefaultAsync(l => l.NodeRemark == task.targetPosition);

            // 解锁源储位
            if (sourceLocation != null)
            {
                sourceLocation.Lock = false;
                await _locations.UpdateAsync(sourceLocation);
            }

            // 解锁目标储位
            if (targetLocation != null)
            {
                targetLocation.Lock = false;
                await _locations.UpdateAsync(targetLocation);
            }

            await _loggerManager.LogAndLogCritical(
                $"[任务取消] {task.requestCode}，已解锁相关储位，" +
                $"起点：{task.sourcePosition}，终点：{task.targetPosition}");
        }


        /// <summary>
        /// 创建新的NDC任务（支持分组任务）
        /// 
        /// 逻辑：
        /// 1. 查询所有待执行的任务（taskStatus = None）
        /// 2. 按任务组号分组
        /// 3. 对于每个任务组，按优先级排序
        /// 4. 只创建优先级最高且前置任务已完成的任务
        /// 5. 如果没有任务组号，按单一任务处理
        /// </summary>
        /// <returns></returns>
        private async Task CreateNewTasks()
        {
            try
            {
                // 获取状态为 None 的任务
                var pendingTasks = await _userTasks.GetListAsync(x => x.taskStatus == TaskStatuEnum.None);
                if (!pendingTasks.Any()) return;

                // 获取所有位置信息
                var locations = await _locations.GetListAsync();

                // 获取未完成的 NDC 任务
                var unfinishedNdcTasks = await _ndcTaskRepos.GetListAsync(
                    x => x.TaskStatus != TaskStatuEnum.TaskFinish &&
                         x.TaskStatus != TaskStatuEnum.Canceled);

                // 按任务组号分组
                var taskGroups = pendingTasks
                    .Where(t => !string.IsNullOrEmpty(t.taskGroupNo))
                    .GroupBy(t => t.taskGroupNo)
                    .ToList();

                // 处理分组任务
                foreach (var group in taskGroups)
                {
                    await ProcessTaskGroup(group.Key, group.ToList(), locations, unfinishedNdcTasks);
                }

                // 处理没有任务组号的单一任务
                var singleTasks = pendingTasks.Where(t => string.IsNullOrEmpty(t.taskGroupNo)).ToList();
                foreach (var task in singleTasks)
                {
                    await ProcessSingleTask(task, locations, unfinishedNdcTasks);
                }
            }
            catch (Exception ex)
            {
                await _loggerManager.LogAndLogError($"创建任务失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 处理分组任务
        /// 
        /// 逻辑：
        /// 1. 按优先级排序任务
        /// 2. 查找优先级最低（数字最小）的待执行任务
        /// 3. 检查前置任务状态：
        ///    - 如果前置任务被取消，当前任务及后续任务也应被取消
        ///    - 如果前置任务未完成，等待前置任务完成
        ///    - 如果前置任务已完成，创建当前任务
        /// </summary>
        private async Task ProcessTaskGroup(string taskGroupNo, List<RCS_UserTasks> groupTasks, List<RCS_Locations> locations, List<NdcTask_Moves> unfinishedNdcTasks)
        {
            try
            {
                // 按优先级排序（数字越小优先级越高）
                var sortedTasks = groupTasks.OrderBy(t => t.priority).ToList();

                // 获取该任务组的所有任务（包括已完成的）
                var allGroupTasks = await _userTasks.GetListAsync(x => x.taskGroupNo == taskGroupNo);

                // 找到第一个待执行的任务
                var nextTask = sortedTasks.FirstOrDefault();
                if (nextTask == null) return;

                // 检查是否已存在相同的未完成 NDC 任务
                if (unfinishedNdcTasks.Any(e => e.SchedulTaskNo == $"{nextTask.requestCode}_{nextTask.ID}"))
                {
                    await _loggerManager.LogAndLogCritical(
                        $"任务组 {taskGroupNo} 的任务 {nextTask.requestCode} 已存在未完成的 NDC 任务，跳过");
                    return;
                }

                // 检查前置任务状态
                var previousTasks = allGroupTasks
                    .Where(t => t.priority < nextTask.priority)
                    .ToList();

                if (previousTasks.Any())
                {
                    // 检查是否有前置任务被取消
                    var canceledPreviousTask = previousTasks.FirstOrDefault(t => t.taskStatus == TaskStatuEnum.Canceled);
                    if (canceledPreviousTask != null)
                    {
                        //把前置任务的储位都解锁了
                       await UnlockTaskLocations(canceledPreviousTask);


                        // 前置任务被取消，需要级联取消当前任务及后续任务
                        await CancelTaskAndFollowing(nextTask, allGroupTasks);
                        await _loggerManager.LogAndLogCritical(
                            $"[分组任务级联取消] 任务组 {taskGroupNo} 的前置任务 {canceledPreviousTask.requestCode} 已取消，" +
                            $"当前任务 {nextTask.requestCode} 及后续任务已级联取消");
                        return;
                    }

                    // 检查前置任务状态
                    bool canExecute;
                    if (nextTask.taskType == TaskTypeEnum.In)
                    {
                        // 入库任务：如果第一条任务执行取货完成，第二条任务就可以下发
                        canExecute = previousTasks.All(t => t.taskStatus >= TaskStatuEnum.PickDown);
                    }
                    else
                    {
                        // 非入库任务：检查所有前置任务是否都已完成
                        canExecute = previousTasks.All(t => t.taskStatus >= TaskStatuEnum.TaskFinish);
                    }

                    if (!canExecute)
                    {
                        //await _loggerManager.LogAndLogCritical(
                        //    $"任务组 {taskGroupNo} 的任务 {nextTask.requestCode}（优先级 {nextTask.priority}）等待前置任务完成");
                        return;
                    }
                }

                // 创建 NDC 任务
                await CreateNdcTask(nextTask, locations);

                // 从 remarks 中提取任务详细类型
                string taskDetail = GetTaskDetail(nextTask);

                await _loggerManager.LogAndLogCritical(
                    $"[分组任务] 任务组 {taskGroupNo} 创建任务：{nextTask.requestCode}，" +
                    $"任务详情：{taskDetail}，" +
                    $"优先级：{nextTask.priority}，" +
                    $"起点：{nextTask.sourcePosition}，" +
                    $"终点：{nextTask.targetPosition}，" +
                    $"栈板号：{nextTask.palletNo ?? "无"}");
            }
            catch (Exception ex)
            {
                await _loggerManager.LogAndLogError($"处理任务组 {taskGroupNo} 失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 级联取消当前任务及后续任务
        /// </summary>
        private async Task CancelTaskAndFollowing(RCS_UserTasks currentTask, List<RCS_UserTasks> allGroupTasks)
        {
            try
            {
                // 获取当前任务及优先级更高的所有任务
                var tasksToCancel = allGroupTasks
                    .Where(t => t.priority >= currentTask.priority && t.taskStatus < TaskStatuEnum.TaskFinish)
                    .ToList();

                foreach (var task in tasksToCancel)
                {
                    // 处理 NDC 任务
                    var ndcTask = await _ndcTaskRepos.FindAsync(x => x.SchedulTaskNo == $"{task.requestCode}_{task.ID}");
                    if (ndcTask != null)
                    {
                        if (ndcTask.TaskStatus == TaskStatuEnum.None || ndcTask.TaskStatus == TaskStatuEnum.CarWash)
                        {
                            ndcTask.SetStatus(TaskStatuEnum.Canceled);
                            await _ndcTaskRepos.UpdateAsync(ndcTask);
                        }
                        else
                        {
                            if (!ndcTask.CancelTask)
                            {
                                ndcTask.CancelTask = true;
                                await _ndcTaskRepos.UpdateAsync(ndcTask);
                            }
                        }
                    }

                    // 更新用户任务状态
                    task.taskStatus = TaskStatuEnum.Canceled;
                    task.IsCancelled = true;
                    await _userTasks.UpdateAsync(task);

                    // 级联取消状态上报
                    await CreateWmsInteraction(task, 3, 3);

                    // 解锁储位
                    await UnlockTaskLocations(task);

                    await _loggerManager.LogAndLogCritical(
                        $"[级联取消] 任务 {task.requestCode} 已取消并解锁（优先级 {task.priority}）");
                }
            }
            catch (Exception ex)
            {
                await _loggerManager.LogAndLogError($"级联取消任务失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 处理单一任务（没有任务组号的任务）
        /// </summary>
        private async Task ProcessSingleTask(RCS_UserTasks task, List<RCS_Locations> locations, List<NdcTask_Moves> unfinishedNdcTasks)
        {
            try
            {
                // 检查是否已存在相同的未完成任务
                if (unfinishedNdcTasks.Any(e => e.SchedulTaskNo == $"{task.requestCode}_{task.ID}"))
                {
                    await _loggerManager.LogAndLogCritical(
                        $"任务 {task.requestCode} 已存在未完成的 NDC 任务，跳过");
                    return;
                }

                // 创建 NDC 任务
                await CreateNdcTask(task, locations);

                // 从 remarks 中提取任务详细类型
                string taskDetail = GetTaskDetail(task);

                await _loggerManager.LogAndLogCritical(
                    $"[单一任务] 创建任务：{task.requestCode}，" +
                    $"任务详情：{taskDetail}，" +
                    $"起点：{task.sourcePosition}，" +
                    $"终点：{task.targetPosition}，" +
                    $"栈板号：{task.palletNo ?? "无"}");
            }
            catch (Exception ex)
            {
                await _loggerManager.LogAndLogError($"处理单一任务 {task.requestCode} 失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 创建 NDC 任务
        /// </summary>
        private async Task CreateNdcTask(RCS_UserTasks task, List<RCS_Locations> locations)
        {
            // 获取起点和终点位置信息
            var pickupLocation = locations.FirstOrDefault(l => l.NodeRemark == task.sourcePosition);
            var unloadLocation = locations.FirstOrDefault(l => l.NodeRemark == task.targetPosition);

            if (pickupLocation == null || unloadLocation == null)
            {
                await _loggerManager.LogAndLogError(
                    $"任务 {task.requestCode} 的起点或终点位置无效。起点：{task.sourcePosition}，终点：{task.targetPosition}");
                task.taskStatus = TaskStatuEnum.Canceled;
                await _userTasks.UpdateAsync(task);
                
                // 起点或终点无效导致的取消状态上报
                await CreateWmsInteraction(task, 3, 3);
                
                return;
            }

            // 检查是否已存在相同的 NDC 任务
            var ndcModel = await _ndcTaskRepos.FirstOrDefaultAsync(x => x.SchedulTaskNo == $"{task.requestCode}_{task.ID}");
            if (ndcModel != null)
            {
                await _loggerManager.LogAndLogCritical($"NDC 任务 {task.requestCode} 已存在，跳过创建");
                return;
            }

            // 创建新的 NDC 任务
            var newTask = new NdcTask_Moves(
                Guid.NewGuid(),                              // Id: Guid
                Guid.NewGuid(),                              // TenantId: Guid
                task.taskType.ToString(),                    // TaskName: string（枚举转字符串，如 "Inbound"）
                0,                                           // TaskNo: int
                $"{task.requestCode}_{task.ID}",                            // SchedulTaskNo: string
                (int)task.taskType,                          // TaskType: int（枚举转int：1=Inbound, 2=Outbound, 3=ParentPallet）
                "K",                                         // TaskMode: string
                Convert.ToInt32(pickupLocation.Name),  // PickupPoint: int（从 NodeRemark 转换）
                pickupLocation.LiftingHeight,                // PickupHeight: int
                Convert.ToInt32(unloadLocation.Name),  // UnloadPoint: int（从 NodeRemark 转换）
                unloadLocation.UnloadHeight,                 // UnloadHeight: int
                0                                // Priority: int（使用任务的优先级）
            );

            await _ndcTaskRepos.InsertAsync(newTask);

            // 从 remarks 中提取任务详细类型
            string taskDetail = GetTaskDetail(task);

            await _loggerManager.LogAndLogCritical(
                $"下发任务号 {task.requestCode}，" +
                $"任务组：{task.taskGroupNo ?? "无"}，" +
                $"任务详情：{taskDetail}，" +
                $"优先级：{task.priority}，" +
                $"任务类型：{task.taskType}({(int)task.taskType})，" +
                $"取料点：{task.sourcePosition}（高度：{pickupLocation.LiftingHeight}），" +
                $"卸料点：{task.targetPosition}（高度：{unloadLocation.UnloadHeight}），" +
                $"栈板号：{task.palletNo ?? "无"}，" +
                $"重量：{task.weight?.ToString() ?? "无"}");
        }

        /// <summary>
        /// 从任务的 remarks 字段中提取任务详细类型
        /// 
        /// 识别规则：
        /// - Server Pack 入库：remarks 包含 "Server Pack"
        /// - DCI 入库：remarks 包含 "DCI"
        /// - Server Pack 出库：remarks 包含 "Server Pack" 和 "出库"
        /// - DCI 出库：remarks 包含 "DCI" 和 "出库"
        /// - 普通出库：remarks 包含 "出库"
        /// - 其他：取 remarks 第一部分（'-' 之前）
        /// </summary>
        private string GetTaskDetail(RCS_UserTasks task)
        {
            if (string.IsNullOrEmpty(task.remarks))
                return "未知";

            string remarks = task.remarks;

            // 优先判断出库任务
            if (remarks.Contains("出库"))
            {
                if (remarks.Contains("Server Pack"))
                    return "Server Pack 出库";
                else if (remarks.Contains("DCI"))
                    return "DCI 出库";
                else
                    return "出库";
            }

            // 判断入库任务
            if (remarks.Contains("Server Pack"))
                return "Server Pack 入库";
            else if (remarks.Contains("DCI"))
                return "DCI 入库";

            // 其他情况，取第一部分
            return remarks.Split('-')[0].Trim();
        }

        /// <summary>
        /// 格式化储位及段口号，去除下划线及其后面的内容
        /// </summary>
        /// <param name="location"></param>
        /// <returns></returns>
        private string FormatLocationNo(string location)
        {
            if (string.IsNullOrEmpty(location)) return location;
            return location.Split('_')[0];
        }
    }
}
