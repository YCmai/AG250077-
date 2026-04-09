using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Service
{
    /// <summary>
    /// PLC命令处理服务
    /// 负责数据库命令队列的处理和PLC通信
    /// </summary>
    public class PlcCommandService
    {
        #region 私有字段

        private DatabaseHelper databaseHelper;
        private Socket socketClient;
        private Thread commandProcessThread;
        private bool isRunning = false;
        private int processInterval = 1000; // 处理间隔（毫秒）

        // 事件委托
        public event Action<string> OnLogMessage;

        #endregion

        #region 构造函数

        /// <summary>
        /// 构造函数
        /// </summary>
        /// <param name="databaseHelper">数据库助手</param>
        /// <param name="socketClient">Socket客户端</param>
        public PlcCommandService(DatabaseHelper databaseHelper, Socket socketClient)
        {
            this.databaseHelper = databaseHelper;
            this.socketClient = socketClient;
        }

        #endregion

        #region 服务控制

        /// <summary>
        /// 启动命令处理服务
        /// </summary>
        public void Start()
        {
            if (isRunning)
            {
                Log("服务已在运行中");
                return;
            }

            isRunning = true;
            commandProcessThread = new Thread(ProcessCommandQueue);
            commandProcessThread.IsBackground = true;
            commandProcessThread.Start();

            Log("命令处理服务已启动");
        }

        /// <summary>
        /// 停止命令处理服务
        /// </summary>
        public void Stop()
        {
            if (!isRunning)
            {
                return;
            }

            isRunning = false;

            if (commandProcessThread != null && commandProcessThread.IsAlive)
            {
                commandProcessThread.Join(1000);
                if (commandProcessThread.IsAlive)
                {
                    commandProcessThread.Abort();
                }
            }

            Log("命令处理服务已停止");
        }

        #endregion

        #region 命令处理

        /// <summary>
        /// 命令队列处理循环（后台线程）
        /// </summary>
        private void ProcessCommandQueue()
        {
            while (isRunning)
            {
                try
                {
                    // 检查Socket连接
                    if (socketClient == null || !socketClient.Connected)
                    {
                        Log("Socket未连接，等待连接...");
                        Thread.Sleep(processInterval);
                        continue;
                    }

                    // 从数据库获取待处理的命令
                    List<PlcCommandQueueItem> pendingCommands = databaseHelper.GetPendingCommands(10);

                    if (pendingCommands.Count == 0)
                    {
                        // 没有待处理命令，等待
                        Thread.Sleep(processInterval);
                        continue;
                    }

                    Log($"发现 {pendingCommands.Count} 个待处理命令");

                    // 处理每个命令
                    foreach (var cmd in pendingCommands)
                    {
                        if (!isRunning)
                            break;

                        ProcessSingleCommand(cmd);
                    }
                }
                catch (Exception ex)
                {
                    Log($"命令处理异常: {ex.Message}");
                    Thread.Sleep(processInterval);
                }
            }
        }

        /// <summary>
        /// 处理单个命令
        /// </summary>
        /// <param name="cmdItem">命令项</param>
        private void ProcessSingleCommand(PlcCommandQueueItem cmdItem)
        {
            try
            {
                Log($"处理命令 ID={cmdItem.Id}, 线号={cmdItem.RollerLineNo}, 段号={cmdItem.RollerSegmentNo}, 命令码=0x{cmdItem.CommandCode:X2}");

                // 更新状态为"发送中"
                databaseHelper.SetCommandSending(cmdItem.Id);

                // 创建命令对象
                RcsCommandBase command = CreateCommandFromDatabaseItem(cmdItem);

                // 发送命令到PLC
                if (SendCommandToPLC(command))
                {
                    // 更新状态为"已发送"
                    databaseHelper.SetCommandSent(cmdItem.Id);
                    Log($"命令 {cmdItem.Id} 发送成功");
                }
                else
                {
                    // 发送失败，更新状态为"失败"
                    databaseHelper.SetCommandFailed(cmdItem.Id, "发送命令失败");
                    Log($"命令 {cmdItem.Id} 发送失败");
                }
            }
            catch (Exception ex)
            {
                Log($"处理命令 ID={cmdItem.Id} 时发生异常: {ex.Message}");
                databaseHelper.SetCommandFailed(cmdItem.Id, ex.Message);
            }
        }

        /// <summary>
        /// 从数据库项创建命令对象
        /// </summary>
        /// <param name="cmdItem">数据库命令项</param>
        /// <returns>命令对象</returns>
        private RcsCommandBase CreateCommandFromDatabaseItem(PlcCommandQueueItem cmdItem)
        {
            // 根据命令码创建相应的命令对象
            switch (cmdItem.CommandCode)
            {
                case PlcProtocolConstants.CMD_QUERY_ROLLER_SEGMENT:
                    return new RcsQueryRollerSegmentCommand(cmdItem.RollerSegmentNo);

                case PlcProtocolConstants.CMD_LOCK_ROLLER_SEGMENT:
                    bool isLocked = cmdItem.Param2 != 0;
                    return new RcsLockRollerSegmentCommand(cmdItem.RollerSegmentNo, isLocked);

                case PlcProtocolConstants.CMD_SET_DESTINATION_ROLLER_SEGMENT:
                    return new RcsSetDestinationRollerSegmentCommand(cmdItem.RollerSegmentNo, cmdItem.Param2);

                default:
                    // 使用自定义命令类支持任意命令码
                    return new RcsCustomCommand(cmdItem.CommandCode, cmdItem.Param1, cmdItem.Param2, cmdItem.RollerLineNo);
            }
        }

        /// <summary>
        /// 发送命令到PLC
        /// </summary>
        /// <param name="command">命令对象</param>
        /// <returns>是否成功</returns>
        private bool SendCommandToPLC(RcsCommandBase command)
        {
            try
            {
                // 将命令对象转换为字节数组
                byte[] commandBytes = command.ToBytes();

                // 发送数据
                int bytesSent = socketClient.Send(commandBytes);

                if (bytesSent == commandBytes.Length)
                {
                    Log($"命令已发送: {command}");
                    return true;
                }
                else
                {
                    Log($"命令发送不完整: 期望 {commandBytes.Length} 字节，实际 {bytesSent} 字节");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Log($"发送命令时发生异常: {ex.Message}");
                return false;
            }
        }

        #endregion

        #region PLC响应处理

        /// <summary>
        /// 处理PLC响应
        /// </summary>
        /// <param name="response">PLC响应对象</param>
        public void HandlePlcResponse(PlcResponse response)
        {
            try
            {
                Log($"收到PLC响应: {response}");

                // 更新滚筒线状态到数据库
                databaseHelper.UpdateRollerStatus(response);

                // TODO: 根据响应更新对应的命令状态
                // 注意：这里需要通过某种方式关联响应和命令
                // 例如：通过命令码+段号+时间戳等方式匹配

                // 示例：更新最近一条对应命令码的命令状态
                UpdateCommandStatusByResponse(response);

                Log($"PLC响应已处理，状态已更新到数据库");
            }
            catch (Exception ex)
            {
                Log($"处理PLC响应时发生异常: {ex.Message}");
            }
        }

        /// <summary>
        /// 根据PLC响应更新对应的命令状态
        /// 注意：这是一个简化的实现，实际应用中可能需要更复杂的匹配逻辑
        /// </summary>
        /// <param name="response">PLC响应</param>
        private void UpdateCommandStatusByResponse(PlcResponse response)
        {
            // 这里需要实现命令和响应的匹配逻辑
            // 由于协议没有提供命令ID，所以这里只能通过命令码和段号匹配
            // 实际应用中可能需要改进协议，添加命令序号或ID

            string responseJson = SerializeResponse(response);

            // 更新最近一条"已发送"状态的对应命令
            try
            {
                // 这里需要根据实际情况实现
                // 简化实现：查找最近一条发送状态的命令，将其标记为已完成
                Log($"响应数据已准备: {responseJson}");
                // databaseHelper.UpdateCommandByCommandCodeAndSegment(response.CommandCode, response.RollerSegmentNo, responseJson);
            }
            catch (Exception ex)
            {
                Log($"更新命令状态失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 序列化PLC响应为JSON字符串
        /// </summary>
        /// <param name="response">PLC响应</param>
        /// <returns>JSON字符串</returns>
        private string SerializeResponse(PlcResponse response)
        {
            StringBuilder json = new StringBuilder();
            json.Append("{");
            json.Append($"\"CommandCode\":{response.CommandCode},");
            json.Append($"\"RollerSegmentNo\":{response.RollerSegmentNo},");
            json.Append($"\"Barcode\":\"{response.GetBarcodeString()}\",");
            json.Append($"\"LockStatus\":{response.LockStatus},");
            json.Append($"\"HasPallet\":{response.HasPallet},");
            json.Append($"\"Weight\":{response.Weight},");
            json.Append($"\"ErrorCode\":{response.ErrorCode},");
            json.Append($"\"ErrorMessage\":\"{response.GetErrorMessage()}\"");
            json.Append("}");

            return json.ToString();
        }

        #endregion

        #region 辅助方法

        /// <summary>
        /// 记录日志
        /// </summary>
        /// <param name="message">日志消息</param>
        private void Log(string message)
        {
            string logEntry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [CommandService] {message}";
            OnLogMessage?.Invoke(logEntry);
        }

        #endregion
    }
}
