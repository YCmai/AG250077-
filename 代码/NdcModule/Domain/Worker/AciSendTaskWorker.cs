using AciModule.Domain.Entitys;
//using AciModule.Domain.Queue;
using AciModule.Domain.Service;
using AciModule.Domain.Shared;
using Microsoft.Extensions.Logging;
using Quartz;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Dynamic.Core;
using System.Threading;
using System.Threading.Tasks;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Repositories;

namespace AciModule.Domain.Worker
{
    public class AciSendTaskWorker : RepeatBackgroundWorkerBase, ITransientDependency
    {
        /// <summary>
        /// 待取消任务的取消指令重试发送计数缓存（Key: NdcTask_Moves.Id, Value: 发送次数）
        /// 用于限制向 NDC 发送订单删除指令的上限次数，防止死循环无限轮询
        /// </summary>
        private static readonly ConcurrentDictionary<Guid, int> _cancelRetryCounts = new ConcurrentDictionary<Guid, int>();

        private static object LockObjct = new object();
        private readonly AciAppManager _aciAppServer;
        private readonly IRepository<NdcTask_Moves> _ndcTask;
        private readonly IGroupMaxTaskCountCategory _groupMaxTaskCountCategory;
        private readonly ILogger<AciSendTaskWorker> _logger;

        public AciSendTaskWorker(
            AciAppManager aciAppServer, 
            IRepository<NdcTask_Moves> NdcTask, 
            IGroupMaxTaskCountCategory groupMaxTaskCountCategory,
            ILogger<AciSendTaskWorker> logger) : base(5)
        {
            _aciAppServer = aciAppServer;
            _ndcTask = NdcTask;
            _groupMaxTaskCountCategory = groupMaxTaskCountCategory;
            _logger = logger;
        }

        //[UnitOfWork]
        public override async Task Execute(IJobExecutionContext context)
        {
            if (_aciAppServer.AciClient.Connected)
            {
                try
                {
                    //lock (LockObjct)
                    //{
                    //获取等待分配Id的所有任务。
                    var waitList = await _ndcTask.GetListAsync(i => i.TaskStatus == TaskStatuEnum.None && i.NdcTaskId == (int)TaskState.Wait);
                    if (waitList.Count != 0) //如果等于0，就直接返回，导致会有存在正常分配索引的任务未能下发出去
                    {
                        var WaitGroups = waitList.GroupBy(p => p.Group);

                        //获取所有已分配的ID
                        var IdHasExecution = (await _ndcTask.GetListAsync(p => p.NdcTaskId != (int)TaskState.Recycled && p.NdcTaskId != (int)TaskState.Wait))//新增
                            .Select(i => i.NdcTaskId).ToList();
                        foreach (var g in WaitGroups)
                        {
                            //id不等于负1,且不是0，则等于执行中的任务，如果执行中的大于设置的值，则不触发任务
                            var IdHasUse = (await _ndcTask.GetListAsync(p => p.NdcTaskId != (int)TaskState.Recycled && p.NdcTaskId != (int)TaskState.Wait && p.Group == g.Key)).Select(i => i.NdcTaskId).ToList();
                            //获取当前组的任务
                            var WaitList = g.OrderByDescending(p => p.Priority).ToList(); //按优先级排序，优先级高的放在前面
                            foreach (var item in WaitList)
                            {
                                var Number = _groupMaxTaskCountCategory.GetMaxTaskCount(item.Group);
                                //如果执行中的小于设置的值
                                if (IdHasUse.Count >= Number)
                                {
                                    var recoveryNDCTaskid = await _ndcTask.GetListAsync(i =>
                                    i.TaskStatus == TaskStatuEnum.TaskFinish ||
                                    i.TaskStatus == TaskStatuEnum.Canceled ||
                                    i.TaskStatus == TaskStatuEnum.InvalidUp ||
                                    i.TaskStatus == TaskStatuEnum.InvalidDown ||
                                    i.TaskStatus == TaskStatuEnum.CanceledWashFinish ||
                                    i.TaskStatus == TaskStatuEnum.RedirectRequest ||
                                    i.TaskStatus == TaskStatuEnum.OrderAgvFinish && i.NdcTaskId != -1);
                                    foreach (var i in recoveryNDCTaskid)
                                    {
                                        i.RecoveryId();
                                    }
                                    await _ndcTask.UpdateManyAsync(recoveryNDCTaskid, true);
                                    break;
                                }
                                var NewId = GetRandom.getIds(IdHasExecution, 1, 10000);
                                if (NewId == 0) break;
                                item.SetNdcId(NewId);
                                await _ndcTask.UpdateAsync(item, true);
                                IdHasUse.Add(NewId);
                                IdHasExecution.Add(NewId);
                            }
                        }

                    }
                    //发送已分配Id但没有收到NDC回复的任务//这里表明任务还没有得到答复
                    var tasks = (await _ndcTask.GetListAsync(i => i.TaskStatus == TaskStatuEnum.None && i.NdcTaskId != (int)TaskState.Wait && i.NdcTaskId != (int)TaskState.Recycled))
                       .OrderBy(i => i.Priority).Select(it => new
                       {
                           it.Id,
                           it.NdcTaskId,
                           it.TaskStatus,
                           it.Priority,
                           it.PickupSite,
                           it.UnloadSite,
                           it.Group
                       }).ToList();
                    foreach (var item in tasks)
                    {
                        List<int> values = new List<int>
                        {
                            item.NdcTaskId,
                            item.PickupSite,
                            item.UnloadSite
                        };
                        _aciAppServer.SendOrderInitial(null, item.NdcTaskId, 1, item.Priority, values.ToArray());
                        Thread.Sleep(1000);
                    }

                    //发送需要取消的任务（需要等发送完任务给NDC再进行取消，避免出现任务不同步问题）
                    var cancelList = await _ndcTask.GetListAsync(i => i.CancelTask && i.TaskStatus > TaskStatuEnum.CarWash && i.TaskStatus < TaskStatuEnum.TaskFinish && !string.IsNullOrEmpty(i.SchedulTaskNo));
                    if (cancelList != null && cancelList.Count > 0)
                    {
                        var activeIds = cancelList.Select(x => x.Id).ToHashSet();
                        // 清理已不再处于待取消列表中的任务重试计数
                        foreach (var key in _cancelRetryCounts.Keys)
                        {
                            if (!activeIds.Contains(key))
                            {
                                _cancelRetryCounts.TryRemove(key, out _);
                            }
                        }

                        foreach (var cancelTask in cancelList)
                        {
                            try
                            {
                                // 防护1：防呆检查。若尚未分配有效 OrderIndex (<= 0)，NDC端并无此单，直接置为 Canceled 闭环
                                if (cancelTask.OrderIndex <= 0)
                                {
                                    var oldStatus = cancelTask.TaskStatus;
                                    cancelTask.SetStatus(TaskStatuEnum.Canceled);
                                    await _ndcTask.UpdateAsync(cancelTask, true);
                                    _cancelRetryCounts.TryRemove(cancelTask.Id, out _);
                                    _logger.LogCritical($"[主动取消-防呆闭环] 任务 {cancelTask.SchedulTaskNo}(Id={cancelTask.Id}, NdcTaskId={cancelTask.NdcTaskId}, OrderIndex={cancelTask.OrderIndex}, 原状态={oldStatus}) 未分配有效索引，直接置为 Canceled 闭环");
                                    continue;
                                }

                                // 防护2：同索引防误杀拦截。
                                // 查询是否存在创建时间更晚、且分配了相同 OrderIndex 的任务。
                                // 若存在，说明该 OrderIndex 已被后来的新任务占用，历史旧任务在 NDC 端早已失效。
                                // 此时严禁向 NDC 发送 OrderDelete，否则会按 OrderIndex 误杀正在运行的新任务！直接将旧任务置为 Canceled 闭环。
                                var newerTaskWithSameIndex = (await _ndcTask.GetListAsync(x =>
                                    x.Id != cancelTask.Id &&
                                    x.OrderIndex == cancelTask.OrderIndex &&
                                    x.CreationTime > cancelTask.CreationTime))
                                    .OrderByDescending(x => x.CreationTime)
                                    .FirstOrDefault();

                                if (newerTaskWithSameIndex != null)
                                {
                                    var oldStatus = cancelTask.TaskStatus;
                                    cancelTask.SetStatus(TaskStatuEnum.Canceled);
                                    await _ndcTask.UpdateAsync(cancelTask, true);
                                    _cancelRetryCounts.TryRemove(cancelTask.Id, out _);
                                    _logger.LogCritical($"[主动取消-防误杀拦截] 任务 {cancelTask.SchedulTaskNo}(Id={cancelTask.Id}, NdcTaskId={cancelTask.NdcTaskId}, OrderIndex={cancelTask.OrderIndex}, 原状态={oldStatus}) 的索引已被新任务 {newerTaskWithSameIndex.SchedulTaskNo}(Id={newerTaskWithSameIndex.Id}, NdcTaskId={newerTaskWithSameIndex.NdcTaskId}, 创建时间={newerTaskWithSameIndex.CreationTime:yyyy-MM-dd HH:mm:ss}) 复用，严禁向NDC发送删除指令，直接置为 Canceled 闭环");
                                    continue;
                                }

                                // 防护3：重试上限闭环防护。最多向 NDC 发送 3 次删除指令（约 15 秒）。
                                // 若 3 次后仍未收到 NDC 的 CancelRequest 事件，说明该订单在 NDC 端已不存在，在此处强制收敛置为 Canceled，杜绝无限死循环。
                                var currentRetry = _cancelRetryCounts.AddOrUpdate(cancelTask.Id, 1, (key, count) => count + 1);
                                if (currentRetry > 3)
                                {
                                    var oldStatus = cancelTask.TaskStatus;
                                    cancelTask.SetStatus(TaskStatuEnum.Canceled);
                                    await _ndcTask.UpdateAsync(cancelTask, true);
                                    _cancelRetryCounts.TryRemove(cancelTask.Id, out _);
                                    _logger.LogCritical($"[主动取消-超时闭环] 任务 {cancelTask.SchedulTaskNo}(Id={cancelTask.Id}, NdcTaskId={cancelTask.NdcTaskId}, OrderIndex={cancelTask.OrderIndex}, 原状态={oldStatus}) 发送取消指令已达最大重试上限(3次)仍未收到NDC取消确认，强制置为 Canceled 闭环，停止轮询");
                                    continue;
                                }

                                // 执行发送 NDC 删除指令并记录关键审计日志
                                _logger.LogCritical($"[主动取消-发送NDC指令] 正在向NDC发送删除订单指令: 任务 {cancelTask.SchedulTaskNo}(Id={cancelTask.Id}, NdcTaskId={cancelTask.NdcTaskId}, OrderIndex={cancelTask.OrderIndex}, 状态={cancelTask.TaskStatus}, 第 {currentRetry}/3 次发送)");
                                var aciCommandData = _aciAppServer.SendOrderDeleteViaOrder(null, cancelTask.OrderIndex);

                                Thread.Sleep(1000);
                            }
                            catch (Exception taskEx)
                            {
                                _logger.LogError(taskEx, $"[主动取消-处理异常] 处理任务 {cancelTask.SchedulTaskNo}(Id={cancelTask.Id}, OrderIndex={cancelTask.OrderIndex}) 取消逻辑时发生异常");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "[AciSendTaskWorker] 执行后台任务轮询时发生未捕获异常");
                }
            }
        }
    }
}
