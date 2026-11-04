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

                await _loggerManager.LogAndLogCritical(
                    $"[主动取消-分组任务处理] 收到任务组 {cancelTask.taskGroupNo} 取消请求（触发任务: {cancelTask.requestCode}, ID={cancelTask.ID}, IsCancelled={cancelTask.IsCancelled}），组内共有 {groupTasks.Count} 个任务");

                // 取消该任务组中所有未完成的任务，并确保全组所有涉及的储位（包含前置已完成任务的接驳位/储位）全部解锁
                foreach (var groupTask in groupTasks)
                {
                    if (groupTask.taskStatus < TaskStatuEnum.TaskFinish)
                    {
                        // 处理 NDC 任务
                        var ndcTask = await _ndcTaskRepos.FindAsync(x => x.SchedulTaskNo == $"{groupTask.requestCode}_{groupTask.ID}");
                        if (ndcTask != null)
                        {
                            if (ndcTask.TaskStatus == TaskStatuEnum.None || ndcTask.TaskStatus == TaskStatuEnum.CarWash)
                            {
                                ndcTask.SetStatus(TaskStatuEnum.Canceled);
                                await _ndcTaskRepos.UpdateAsync(ndcTask);
                                await _loggerManager.LogAndLogCritical(
                                    $"[主动取消-分组NDC任务直接取消] 任务组 {cancelTask.taskGroupNo} 中的 NDC 任务 {ndcTask.SchedulTaskNo}(NdcTaskId={ndcTask.NdcTaskId}) 状态置为 Canceled");
                            }
                            else
                            {
                                if (!ndcTask.CancelTask)
                                {
                                    ndcTask.CancelTask = true;
                                    await _ndcTaskRepos.UpdateAsync(ndcTask);
                                    await _loggerManager.LogAndLogCritical(
                                        $"[主动取消-分组NDC任务标记取消] 任务组 {cancelTask.taskGroupNo} 中的 NDC 任务 {ndcTask.SchedulTaskNo}(NdcTaskId={ndcTask.NdcTaskId}, 状态={ndcTask.TaskStatus}) 标记 CancelTask=true 待发送取消");
                                }
                            }
                        }

                        // 更新用户任务状态
                        var prevStatus = groupTask.taskStatus;
                        groupTask.taskStatus = TaskStatuEnum.Canceled;
                        groupTask.IsCancelled = true;
                        groupTask.endTime = DateTime.Now;
                        groupTask.executedTime = DateTime.Now;
                        await _userTasks.UpdateAsync(groupTask);

                        await _loggerManager.LogAndLogCritical(
                            $"[主动取消-分组用户任务取消] 任务组 {cancelTask.taskGroupNo} 中的任务 {groupTask.requestCode}(ID={groupTask.ID}, 原状态={prevStatus}) 已置为 Canceled，IsCancelled 置为 true");
                    }

                    // 无论该子任务是未完成还是已完成，取消时统一对其起点和终点执行解锁（特别是同组前置任务留下的中转接驳位成对解锁）
                    await _loggerManager.LogAndLogCritical(
                        $"[主动取消-全组储位解锁巡检] 正在为任务组 {cancelTask.taskGroupNo} 中的子任务 {groupTask.requestCode}(ID={groupTask.ID}, 优先级={groupTask.priority}, 状态={groupTask.taskStatus}) 释放起点[{groupTask.sourcePosition}]与终点[{groupTask.targetPosition}]");
                    await UnlockTaskLocations(groupTask);
                }
                
                // 进行任务组取消上报
                await CreateWmsInteraction(cancelTask, 3, 3);
                await _loggerManager.LogAndLogCritical(
                    $"[任务组状态上报] 任务组 {cancelTask.taskGroupNo} 任务取消上报完成");

                await _loggerManager.LogAndLogCritical(
                    $"[分组任务取消] 任务组 {cancelTask.taskGroupNo} 的所有未完成任务已处理取消完毕，全组所有关联储位已检查解锁");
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
                await _loggerManager.LogAndLogCritical(
                    $"[主动取消-单一任务处理] 收到单一任务取消请求: {cancelTask.requestCode}(ID={cancelTask.ID}, 原状态={cancelTask.taskStatus}, IsCancelled={cancelTask.IsCancelled})");

                var ndcTask = await _ndcTaskRepos.FindAsync(x => x.SchedulTaskNo == $"{cancelTask.requestCode}_{cancelTask.ID}");

                if (ndcTask != null)
                {
                    // 要把储位的分配状态也去掉
                    if (ndcTask.TaskStatus == TaskStatuEnum.None || ndcTask.TaskStatus == TaskStatuEnum.CarWash)
                    {
                        ndcTask.SetStatus(TaskStatuEnum.Canceled);
                        await _ndcTaskRepos.UpdateAsync(ndcTask);
                        await _loggerManager.LogAndLogCritical(
                            $"[主动取消-单一NDC任务直接取消] NDC 任务 {ndcTask.SchedulTaskNo}(NdcTaskId={ndcTask.NdcTaskId}) 状态置为 Canceled");
                    }
                    else
                    {
                        if (!ndcTask.CancelTask)
                        {
                            ndcTask.CancelTask = true;
                            await _ndcTaskRepos.UpdateAsync(ndcTask);
                            await _loggerManager.LogAndLogCritical(
                                $"[主动取消-单一NDC任务标记取消] NDC 任务 {ndcTask.SchedulTaskNo}(NdcTaskId={ndcTask.NdcTaskId}, 状态={ndcTask.TaskStatus}) 标记 CancelTask=true 待发送取消");
                        }
                    }
                }
                else
                {
                    cancelTask.taskStatus = TaskStatuEnum.Canceled;
                    cancelTask.IsCancelled = true;
                    cancelTask.endTime = DateTime.Now;
                    cancelTask.executedTime = DateTime.Now;
                    await _userTasks.UpdateAsync(cancelTask);
                    // 解锁储位
                    await UnlockTaskLocations(cancelTask);
                }

                await _loggerManager.LogAndLogCritical(
                    $"[单一任务取消] 任务 {cancelTask.requestCode}(ID={cancelTask.ID}) 已取消并解锁储位");
                    
                // 进行单一下拉上报
                await CreateWmsInteraction(cancelTask, 3, 3);
                await _loggerManager.LogAndLogCritical(
                    $"[任务状态上报] 任务 {cancelTask.requestCode} 任务取消上报完成");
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
            // 获取未完成的任务：排除已完成、已取消及所有异常终止状态
            var taskStatusesToExclude = new List<TaskStatuEnum> 
            { 
                TaskStatuEnum.Canceled, 
                TaskStatuEnum.TaskFinish,
                TaskStatuEnum.CanceledWashFinish,
                TaskStatuEnum.InvalidUp,
                TaskStatuEnum.InvalidDown,
                TaskStatuEnum.RedirectRequest
            };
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

                // 首次开始执行时记录开始时间
                if (userTask.startTime == null && ndcTask.TaskStatus >= TaskStatuEnum.TaskStart)
                {
                    userTask.startTime = DateTime.Now;
                }

                // 记录最近更新/执行时间
                userTask.executedTime = DateTime.Now;

                // 处理任务状态上报-全部任务都要上传
                //if (userTask.taskType == TaskTypeEnum.In || userTask.taskType == TaskTypeEnum.Out)
                //{
                    await HandleTaskStatusReport(userTask, oldStatus, ndcTask.TaskStatus);
                //}

                // 处理储位状态，如果是完成的任务，这里如果是出库任务，会发送目标段给滚筒的。
                if (ndcTask.TaskStatus == TaskStatuEnum.TaskFinish)
                {
                    userTask.endTime = DateTime.Now;
                    await HandleTaskFinish(userTask);
                }
                else if (ndcTask.TaskStatus == TaskStatuEnum.Canceled || 
                         ndcTask.TaskStatus == TaskStatuEnum.RedirectRequest ||
                         ndcTask.TaskStatus == TaskStatuEnum.CanceledWashFinish ||
                         ndcTask.TaskStatus == TaskStatuEnum.InvalidUp ||
                         ndcTask.TaskStatus == TaskStatuEnum.InvalidDown)
                {
                    userTask.endTime = DateTime.Now;
                    await CreateWmsInteraction(userTask, 3, 3);
                    await _loggerManager.LogAndLogCritical(
                        $"[任务状态同步-NDC取消/异常终止] 任务 {userTask.requestCode}(ID={userTask.ID}, 任务组={userTask.taskGroupNo ?? "无"}, 原IsCancelled={userTask.IsCancelled}) 状态由 {oldStatus} 同步为底层NDC状态 {ndcTask.TaskStatus}(NdcTaskId={ndcTask.NdcTaskId})，执行储位解锁与取消流程");
                    await HandleTaskCancel(userTask);
                }

                // 更新用户任务
                await _userTasks.UpdateAsync(userTask);

                await _loggerManager.LogAndLogCritical(
                    $"[任务状态更新完成] 任务 {userTask.requestCode}(ID={userTask.ID}) 状态由 {oldStatus} 变更为 {userTask.taskStatus} (IsCancelled={userTask.IsCancelled})，" +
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

                // 仅对正常主流程状态进行跨越补报，避免 1 -> 30/33 这类取消跳转被误判为已完成取/卸货
                var isNormalForwardStatus = newStatus >= TaskStatuEnum.TaskStart && newStatus <= TaskStatuEnum.TaskFinish;

                // 取货完成状态：旧状态还没到 PickDown，新状态在正常流程内且已经 >= PickDown，说明跨越了取货完成
                if (isNormalForwardStatus && oldStatus < TaskStatuEnum.PickDown && newStatus >= TaskStatuEnum.PickDown)
                {
                    await CreateWmsInteraction(userTask, 3, 1);
                    await _loggerManager.LogAndLogCritical(
                        $"[任务状态上报] 任务 {userTask.requestCode} 取货完成");

                    // 1. 如果起点是接驳位（以 09H 开头，支持单条移库/出入库任务与分组任务），取货完成立即清空接驳位成对 _1 与 _2 的物料标记，并同步成对解锁
                    if (IsHandoverPosition(userTask.sourcePosition))
                    {
                        await UpdateHandoverLocationPairMaterial(userTask.sourcePosition, null, $"取货完成-任务{userTask.requestCode}");
                        await UnlockHandoverPairAsync(userTask.sourcePosition);
                    }

                    // 2. 如果是分组任务的后续段（如第二段，中转位 -> 目标位）取货完成，说明货物已离开中转位，清空中转位物料标记并解锁储位
                    if (!string.IsNullOrEmpty(userTask.taskGroupNo) && userTask.priority > 1)
                    {
                        // 清空并解锁当前第二段任务的起点中转储位（双字段容错查找）
                        var sourceLoc = await FindLocationAsync(userTask.sourcePosition);
                        if (sourceLoc != null)
                        {
                            sourceLoc.MaterialCode = null;
                            sourceLoc.Lock = false;
                            await _locations.UpdateAsync(sourceLoc);
                            await _loggerManager.LogAndLogCritical(
                                $"[中转位物料释放与解锁] 任务组 {userTask.taskGroupNo} 的后续任务 {userTask.requestCode} 从第二段中转起点 {userTask.sourcePosition} 取货完成，已清空物料标记并解锁储位");
                        }

                        // 同时同步清空并解锁同组第一段任务的终点中转储位（双字段容错查找）
                        var prevTask = await _userTasks.FirstOrDefaultAsync(x => x.taskGroupNo == userTask.taskGroupNo && x.priority == 1);
                        if (prevTask != null && !string.IsNullOrEmpty(prevTask.targetPosition) && prevTask.targetPosition != userTask.sourcePosition)
                        {
                            var prevTargetLoc = await FindLocationAsync(prevTask.targetPosition);
                            if (prevTargetLoc != null)
                            {
                                prevTargetLoc.MaterialCode = null;
                                prevTargetLoc.Lock = false;
                                await _locations.UpdateAsync(prevTargetLoc);
                                await _loggerManager.LogAndLogCritical(
                                    $"[中转位物料释放与解锁-联动] 任务组 {userTask.taskGroupNo} 同步清空并解锁第一段中转终点 {prevTask.targetPosition} 物料与锁定状态");
                            }
                        }
                    }
                }

                // 卸货完成状态：旧状态还没到 UnloadDown，新状态在正常流程内且已经 >= UnloadDown，说明跨越了卸货完成
                if (isNormalForwardStatus && oldStatus < TaskStatuEnum.UnloadDown && newStatus >= TaskStatuEnum.UnloadDown)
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

            // 处理出库任务完成（分组第二条或单条出库任务）：发送 PLC 目的段指令
            if (userTask.taskType == TaskTypeEnum.Out)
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
        /// 处理单一任务完成：立即解锁源储位和目标储位，并更新物料状态
        /// </summary>
        private async Task HandleSingleTaskFinish(RCS_UserTasks userTask)
        {
            var sourceLocation = await FindLocationAsync(userTask.sourcePosition);
            var targetLocation = await FindLocationAsync(userTask.targetPosition);

            // 1. 处理源储位（解锁与物料清空）
            if (sourceLocation != null)
            {
                // 如果源储位是接驳位（09H 开头，支持单条移库/出入库任务及分组任务），结单时做兜底清空成对接驳位物料并成对解锁
                if (IsHandoverPosition(userTask.sourcePosition))
                {
                    await UpdateHandoverLocationPairMaterial(userTask.sourcePosition, null, $"结单清空兜底-任务{userTask.requestCode}");
                    await UnlockHandoverPairAsync(userTask.sourcePosition);
                }
                else
                {
                    sourceLocation.Lock = false;

                    if (userTask.taskType == TaskTypeEnum.ParentPallet && string.IsNullOrEmpty(userTask.taskGroupNo))
                    {
                        sourceLocation.MaterialCode = null;
                    }
                    else if (!string.IsNullOrEmpty(userTask.taskGroupNo) && userTask.priority > 1)
                    {
                        // 第二段任务完成时，双重保障确保源中转位物料标记已清空
                        sourceLocation.MaterialCode = null;

                        // 同时同步清空同组第一段任务的终点中转储位
                        var prevTask = await _userTasks.FirstOrDefaultAsync(x => x.taskGroupNo == userTask.taskGroupNo && x.priority == 1);
                        if (prevTask != null && !string.IsNullOrEmpty(prevTask.targetPosition) && prevTask.targetPosition != userTask.sourcePosition)
                        {
                            var prevTargetLoc = await FindLocationAsync(prevTask.targetPosition);
                            if (prevTargetLoc != null && !string.IsNullOrEmpty(prevTargetLoc.MaterialCode))
                            {
                                prevTargetLoc.MaterialCode = null;
                                await _locations.UpdateAsync(prevTargetLoc);
                                await _loggerManager.LogAndLogCritical(
                                    $"[中转位物料释放-结单兜底] 任务组 {userTask.taskGroupNo} 第二段任务 {userTask.requestCode} 结单，同步清空第一段中转终点 {prevTask.targetPosition} 物料标记");
                            }
                        }
                    }
                    else if (userTask.taskType == TaskTypeEnum.Transfer || userTask.taskType == TaskTypeEnum.Out)
                    {
                        // 移库任务或普通出库任务：源储位清空物料标记
                        sourceLocation.MaterialCode = null;
                    }

                    await _locations.UpdateAsync(sourceLocation);
                }
            }
            else
            {
                // 若源储位是接驳位但 FindLocationAsync 没找到单一对象，依然尝试成对解锁
                if (IsHandoverPosition(userTask.sourcePosition))
                {
                    await UnlockHandoverPairAsync(userTask.sourcePosition);
                }
            }

            // 2. 处理目标储位（解锁与物料写入）
            if (targetLocation != null)
            {
                // 如果终点是接驳位（以 09H 开头）
                if (IsHandoverPosition(userTask.targetPosition))
                {
                    string matCode = !string.IsNullOrEmpty(userTask.palletNo) ? userTask.palletNo : "Cargo";
                    await UpdateHandoverLocationPairMaterial(userTask.targetPosition, matCode, $"放货完成-任务{userTask.requestCode}");

                    // 区分单任务与分组任务：
                    // - 单条任务（移库/出入库）：没有后续第二段，结单时立即成对解锁终点接驳位
                    // - 分组任务第一段：终点是中转接驳位，保持锁定 (Lock=true)，等待第二段取货 (PickDown) 时再同步解锁
                    if (string.IsNullOrEmpty(userTask.taskGroupNo))
                    {
                        await UnlockHandoverPairAsync(userTask.targetPosition);
                    }
                    else
                    {
                        await _loggerManager.LogAndLogCritical(
                            $"[分组中转接驳位锁定保护] 任务组 {userTask.taskGroupNo} 第一段任务 {userTask.requestCode} 完成，终点接驳位 {userTask.targetPosition} 已标记物料并继续保持锁定，等待后续第二段取货时解锁");
                    }
                }
                else
                {
                    if (userTask.taskType == TaskTypeEnum.ParentPallet && string.IsNullOrEmpty(userTask.taskGroupNo))
                    {
                        targetLocation.MaterialCode = "parent_pallet";
                        targetLocation.Lock = false;
                    }
                    else if (!string.IsNullOrEmpty(userTask.taskGroupNo) && userTask.priority == 1)
                    {
                        // 分组任务第一段（起点 -> 中转位）完成时，在中转位标记当前物料/托盘，保持锁定
                        string matCode = !string.IsNullOrEmpty(userTask.palletNo) ? userTask.palletNo : "Cargo";
                        targetLocation.MaterialCode = matCode;
                        await _loggerManager.LogAndLogCritical(
                            $"[中转位物料标记] 任务组 {userTask.taskGroupNo} 的第一段任务 {userTask.requestCode} 完成，第一段中转终点 {userTask.targetPosition} 已标记物料: {matCode} (保持锁定待第二段取货)");

                        // 同时同步标记同组第二段任务的起点中转储位
                        var nextTask = await _userTasks.FirstOrDefaultAsync(x => x.taskGroupNo == userTask.taskGroupNo && x.priority == 2);
                        if (nextTask != null && !string.IsNullOrEmpty(nextTask.sourcePosition) && nextTask.sourcePosition != userTask.targetPosition)
                        {
                            var nextSourceLocation = await FindLocationAsync(nextTask.sourcePosition);
                            if (nextSourceLocation != null)
                            {
                                nextSourceLocation.MaterialCode = matCode;
                                await _locations.UpdateAsync(nextSourceLocation);
                                await _loggerManager.LogAndLogCritical(
                                    $"[中转位物料标记-联动] 任务组 {userTask.taskGroupNo} 同步标记第二段中转起点 {nextTask.sourcePosition} 物料: {matCode}");
                            }
                        }
                    }
                    else if (userTask.taskType == TaskTypeEnum.Transfer || userTask.taskType == TaskTypeEnum.In)
                    {
                        // 移库任务或普通入库任务：终点写入物料/托盘号并解锁
                        string matCode = !string.IsNullOrEmpty(userTask.palletNo) ? userTask.palletNo : "Cargo";
                        targetLocation.MaterialCode = matCode;
                        targetLocation.Lock = false;
                    }
                    else
                    {
                        targetLocation.Lock = false;
                    }

                    await _locations.UpdateAsync(targetLocation);
                }
            }
            else
            {
                // 若终点是接驳位且为单条任务，依然尝试成对解锁
                if (IsHandoverPosition(userTask.targetPosition) && string.IsNullOrEmpty(userTask.taskGroupNo))
                {
                    await UnlockHandoverPairAsync(userTask.targetPosition);
                }

                await _loggerManager.LogAndLogCritical(
                    $"[储位查找警报] 任务 {userTask.requestCode} 完成时未在储位表中匹配到目标储位 {userTask.targetPosition}");
            }
        }

       

        /// <summary>
        /// 处理出库任务的 PLC 指令
        /// 当出库任务完成时（分组第二条或单条任务），发送 PLC 设置目的段指令
        /// - DCI 出库：在 M401 设置目的段
        /// - ServerPack 出库：在 M201 设置目的段
        /// </summary>
        private async Task HandleDciOutboundPlcCommand(RCS_UserTasks userTask)
        {
            try
            {
                // 兼容：分组第二条任务 (priority == 2) 或 单条出库任务 (taskGroupNo 为空)
                bool isGroupSecond = !string.IsNullOrEmpty(userTask.taskGroupNo) && userTask.priority == 2;
                bool isSingleOutbound = string.IsNullOrEmpty(userTask.taskGroupNo);

                if (!isGroupSecond && !isSingleOutbound) return;

                var tar = await _wmmTasks.FirstOrDefaultAsync(x => x.RequestId == userTask.requestCode || x.TaskNo == userTask.taskCode);

                if (tar == null)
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
        /// 解锁接驳位及其成对关联储位（_1 与 _2）
        /// </summary>
        private async Task UnlockHandoverPairAsync(string? position)
        {
            if (string.IsNullOrWhiteSpace(position) || !IsHandoverPosition(position)) return;

            string trimmed = position.Trim();
            string baseName = trimmed;
            if (baseName.EndsWith("_1", StringComparison.OrdinalIgnoreCase) || baseName.EndsWith("_2", StringComparison.OrdinalIgnoreCase))
            {
                baseName = baseName.Substring(0, baseName.Length - 2);
            }

            var pairNames = new[] { $"{baseName}_1", $"{baseName}_2", baseName, trimmed };
            var unlockedIds = new HashSet<int>();

            await _loggerManager.LogAndLogCritical(
                $"[成对接驳位解锁-开始] 针对接驳位编码 {position} 展开成对候选查找: [{string.Join(", ", pairNames.Distinct())}]");

            foreach (var posName in pairNames.Distinct())
            {
                var loc = await FindLocationAsync(posName);
                if (loc != null && !unlockedIds.Contains(loc.Id))
                {
                    unlockedIds.Add(loc.Id);
                    bool prevLock = loc.Lock;
                    if (loc.Lock)
                    {
                        // 安全拦截：检查当前接驳位是否已被其他未完成任务占用（作为终点且未完成放货结单，或作为起点且尚未取走货物）
                        var activeTask = await _userTasks.FirstOrDefaultAsync(t => 
                            !t.IsCancelled && 
                            ((t.targetPosition == posName && t.taskStatus < TaskStatuEnum.TaskFinish) ||
                             (t.sourcePosition == posName && t.taskStatus < TaskStatuEnum.PickDown)));

                        if (activeTask != null)
                        {
                            await _loggerManager.LogAndLogCritical(
                                $"[成对接驳位解锁-安全拦截] 接驳储位 {loc.NodeRemark ?? loc.Name} (ID={loc.Id}) 仍有在途/在位任务 {activeTask.requestCode}(ID={activeTask.ID}, 状态={activeTask.taskStatus}) 占用中，禁止解锁，保持 Lock=true");
                            continue;
                        }

                        loc.Lock = false;
                        await _locations.UpdateAsync(loc);
                        await _loggerManager.LogAndLogCritical(
                            $"[成对接驳位解锁-已解锁] 接驳储位 {loc.NodeRemark ?? loc.Name} (ID={loc.Id}, 原Lock={prevLock}) 状态已置为 Lock=false");
                    }
                    else
                    {
                        await _loggerManager.LogAndLogCritical(
                            $"[成对接驳位解锁-无需重复解] 接驳储位 {loc.NodeRemark ?? loc.Name} (ID={loc.Id}) 当前本身已处于未锁定状态(Lock=false)");
                    }
                }
            }
        }

        /// <summary>
        /// 解锁任务相关的储位（支持接驳位成对 _1 与 _2 同步解锁）
        /// </summary>
        private async Task UnlockTaskLocations(RCS_UserTasks task)
        {
            // 解锁源储位（若是接驳位则成对解锁）
            if (IsHandoverPosition(task.sourcePosition))
            {
                await _loggerManager.LogAndLogCritical(
                    $"[储位解锁-源接驳位] 任务 {task.requestCode}(ID={task.ID}, 任务组={task.taskGroupNo ?? "无"}) 起点为接驳位 {task.sourcePosition}，执行成对解锁");
                await UnlockHandoverPairAsync(task.sourcePosition);
            }
            else
            {
                var sourceLocation = await FindLocationAsync(task.sourcePosition);
                if (sourceLocation != null)
                {
                    if (sourceLocation.Lock)
                    {
                        sourceLocation.Lock = false;
                        await _locations.UpdateAsync(sourceLocation);
                        await _loggerManager.LogAndLogCritical(
                            $"[储位解锁-源普通储位] 任务 {task.requestCode}(ID={task.ID}) 起点储位 {task.sourcePosition}(ID={sourceLocation.Id}) 成功解锁置为 Lock=false");
                    }
                }
                else
                {
                    await _loggerManager.LogAndLogCritical(
                        $"[储位解锁-源储位未查到] 任务 {task.requestCode}(ID={task.ID}) 起点 {task.sourcePosition} 在储位表中未匹配到实体");
                }
            }

            // 解锁目标储位（若是接驳位则成对解锁）
            if (IsHandoverPosition(task.targetPosition))
            {
                await _loggerManager.LogAndLogCritical(
                    $"[储位解锁-目标接驳位] 任务 {task.requestCode}(ID={task.ID}, 任务组={task.taskGroupNo ?? "无"}) 终点为接驳位 {task.targetPosition}，执行成对解锁");
                await UnlockHandoverPairAsync(task.targetPosition);
            }
            else
            {
                var targetLocation = await FindLocationAsync(task.targetPosition);
                if (targetLocation != null)
                {
                    if (targetLocation.Lock)
                    {
                        targetLocation.Lock = false;
                        await _locations.UpdateAsync(targetLocation);
                        await _loggerManager.LogAndLogCritical(
                            $"[储位解锁-目标普通储位] 任务 {task.requestCode}(ID={task.ID}) 终点储位 {task.targetPosition}(ID={targetLocation.Id}) 成功解锁置为 Lock=false");
                    }
                }
                else
                {
                    await _loggerManager.LogAndLogCritical(
                        $"[储位解锁-目标储位未查到] 任务 {task.requestCode}(ID={task.ID}) 终点 {task.targetPosition} 在储位表中未匹配到实体");
                }
            }

            await _loggerManager.LogAndLogCritical(
                $"[储位解锁处理完毕] 任务 {task.requestCode}(ID={task.ID})，起点：{task.sourcePosition}，终点：{task.targetPosition}");
        }

        /// <summary>
        /// 根据编码或备注查找储位（支持 NodeRemark 和 Name 双字段匹配及去空格容错）
        /// </summary>
        private async Task<RCS_Locations?> FindLocationAsync(string? positionCode)
        {
            if (string.IsNullOrWhiteSpace(positionCode)) return null;
            var trimmed = positionCode.Trim();
            return await _locations.FirstOrDefaultAsync(l => 
                l.NodeRemark == trimmed || 
                l.Name == trimmed || 
                l.NodeRemark == positionCode || 
                l.Name == positionCode);
        }

        /// <summary>
        /// 判断是否为接驳位（以 09H 开头）
        /// </summary>
        private bool IsHandoverPosition(string? position)
        {
            if (string.IsNullOrWhiteSpace(position)) return false;
            return position.Trim().StartsWith("09H", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 更新接驳位及其成对关联储位（_1 与 _2）的物料编码（MaterialCode）
        /// </summary>
        /// <param name="position">接驳位编码（如 09H0100B_2）</param>
        /// <param name="materialCode">物料编码/托盘号，若为 null 则清空</param>
        /// <param name="actionDesc">业务动作描述</param>
        private async Task UpdateHandoverLocationPairMaterial(string? position, string? materialCode, string actionDesc)
        {
            if (!IsHandoverPosition(position)) return;

            string trimmed = position!.Trim();
            var posList = new List<string> { trimmed };

            if (trimmed.EndsWith("_1"))
            {
                posList.Add(trimmed.Substring(0, trimmed.Length - 2) + "_2");
            }
            else if (trimmed.EndsWith("_2"))
            {
                posList.Add(trimmed.Substring(0, trimmed.Length - 2) + "_1");
            }
            else
            {
                posList.Add(trimmed + "_1");
                posList.Add(trimmed + "_2");
            }

            foreach (var pos in posList.Distinct())
            {
                var loc = await FindLocationAsync(pos);
                if (loc != null)
                {
                    // 若是清空物料标记，检查是否有其他在途/在位任务正在占用该储位，若有则跳过清空以防误清
                    if (string.IsNullOrEmpty(materialCode))
                    {
                        var activeTask = await _userTasks.FirstOrDefaultAsync(t => 
                            !t.IsCancelled && 
                            ((t.targetPosition == pos && t.taskStatus < TaskStatuEnum.TaskFinish) ||
                             (t.sourcePosition == pos && t.taskStatus < TaskStatuEnum.PickDown)));

                        if (activeTask != null)
                        {
                            await _loggerManager.LogAndLogCritical(
                                $"[接驳位物料清空-安全拦截] 接驳储位 {loc.NodeRemark ?? loc.Name} 仍有在途/在位任务 {activeTask.requestCode}(ID={activeTask.ID}) 占用中，跳过物料清空");
                            continue;
                        }
                    }

                    loc.MaterialCode = materialCode;
                    await _locations.UpdateAsync(loc);
                    await _loggerManager.LogAndLogCritical(
                        $"[接驳位物料更新-{actionDesc}] 接驳储位 {loc.NodeRemark ?? loc.Name} 物料标记已更新为: {(materialCode ?? "空(已清空)")}");
                }
            }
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
                        await _loggerManager.LogAndLogCritical(
                            $"[分组任务级联取消-前置检查] 任务组 {taskGroupNo} 发现前置任务 {canceledPreviousTask.requestCode}(ID={canceledPreviousTask.ID}, 优先级={canceledPreviousTask.priority}, IsCancelled={canceledPreviousTask.IsCancelled}) 处于 Canceled 状态，准备级联取消当前任务 {nextTask.requestCode}(ID={nextTask.ID}, 优先级={nextTask.priority}) 及后续任务");

                        //把前置任务的储位都解锁了
                        await UnlockTaskLocations(canceledPreviousTask);

                        // 前置任务被取消，需要级联取消当前任务及后续任务
                        await CancelTaskAndFollowing(nextTask, allGroupTasks);
                        await _loggerManager.LogAndLogCritical(
                            $"[分组任务级联取消-完成] 任务组 {taskGroupNo} 的前置任务 {canceledPreviousTask.requestCode} 已取消，" +
                            $"当前任务 {nextTask.requestCode} 及后续任务已全部级联取消完成");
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

                await _loggerManager.LogAndLogCritical(
                    $"[级联取消-开始处理] 任务组 {currentTask.taskGroupNo} 从任务 {currentTask.requestCode}(ID={currentTask.ID}, 优先级={currentTask.priority}) 开始，共筛选出 {tasksToCancel.Count} 个待级联取消的任务");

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
                            await _loggerManager.LogAndLogCritical(
                                $"[级联取消-NDC任务直接取消] 任务组 {task.taskGroupNo} 的 NDC 任务 {ndcTask.SchedulTaskNo}(NdcTaskId={ndcTask.NdcTaskId}) 状态置为 Canceled");
                        }
                        else
                        {
                            if (!ndcTask.CancelTask)
                            {
                                ndcTask.CancelTask = true;
                                await _ndcTaskRepos.UpdateAsync(ndcTask);
                                await _loggerManager.LogAndLogCritical(
                                    $"[级联取消-NDC任务标记取消] 任务组 {task.taskGroupNo} 的 NDC 任务 {ndcTask.SchedulTaskNo}(NdcTaskId={ndcTask.NdcTaskId}, 状态={ndcTask.TaskStatus}) 标记 CancelTask=true 待发送取消");
                            }
                        }
                    }

                    // 更新用户任务状态
                    var prevStatus = task.taskStatus;
                    task.taskStatus = TaskStatuEnum.Canceled;
                    task.IsCancelled = true;
                    task.endTime = DateTime.Now;
                    task.executedTime = DateTime.Now;
                    await _userTasks.UpdateAsync(task);

                    // 级联取消状态上报
                    await CreateWmsInteraction(task, 3, 3);

                    // 解锁储位
                    await UnlockTaskLocations(task);

                    await _loggerManager.LogAndLogCritical(
                        $"[级联取消-单项执行] 任务 {task.requestCode}(ID={task.ID}, 任务组={task.taskGroupNo}, 优先级={task.priority}, 原状态={prevStatus}, 原IsCancelled={task.IsCancelled}) 状态已置为 Canceled，IsCancelled 置为 true 并解锁储位");
                }

                // 确保任务组内所有任务（包含前置已完成任务）涉及的储位全部检查解锁
                foreach (var groupTask in allGroupTasks)
                {
                    await UnlockTaskLocations(groupTask);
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
            // 获取起点和终点位置信息（双字段容错查找）
            string src = task.sourcePosition?.Trim() ?? "";
            string tgt = task.targetPosition?.Trim() ?? "";
            var pickupLocation = locations.FirstOrDefault(l => l.NodeRemark == src || l.Name == src || l.NodeRemark == task.sourcePosition || l.Name == task.sourcePosition);
            var unloadLocation = locations.FirstOrDefault(l => l.NodeRemark == tgt || l.Name == tgt || l.NodeRemark == task.targetPosition || l.Name == task.targetPosition);

            if (pickupLocation == null || unloadLocation == null)
            {
                string invalidReason = "";
                if (pickupLocation == null && unloadLocation == null)
                    invalidReason = $"起点储位[{task.sourcePosition}]和终点储位[{task.targetPosition}]在储位表中均不存在";
                else if (pickupLocation == null)
                    invalidReason = $"起点储位[{task.sourcePosition}]在储位表中不存在";
                else
                    invalidReason = $"终点储位[{task.targetPosition}]在储位表中不存在";

                await _loggerManager.LogAndLogError(
                    $"[创建NDC任务失败-库位无效直接取消] 任务 {task.requestCode}(ID={task.ID}, 任务组={task.taskGroupNo ?? "无"}, 原IsCancelled={task.IsCancelled}) 因【{invalidReason}】被直接置为 Canceled 并上报 WMS！(注: 此场景不修改IsCancelled)");
                task.taskStatus = TaskStatuEnum.Canceled;
                task.endTime = DateTime.Now;
                task.executedTime = DateTime.Now;
                await _userTasks.UpdateAsync(task);
                
                // 起点或终点无效导致的取消状态上报
                await CreateWmsInteraction(task, 3, 3);
                
                // 解锁可能占用的储位
                await UnlockTaskLocations(task);
                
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
