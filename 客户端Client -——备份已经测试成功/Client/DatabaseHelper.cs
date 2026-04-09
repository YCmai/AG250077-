using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Text;

namespace Service
{
    /// <summary>
    /// 数据库操作辅助类
    /// 用于管理PLC命令队列和响应数据
    /// </summary>
    public class DatabaseHelper
    {
        #region 私有字段

        /// <summary>
        /// 数据库连接字符串
        /// </summary>
        private string connectionString;

        #endregion

        #region 构造函数

        /// <summary>
        /// 构造函数
        /// </summary>
        /// <param name="connectionString">数据库连接字符串</param>
        public DatabaseHelper(string connectionString)
        {
            this.connectionString = connectionString;
        }

        #endregion

        #region 命令队列操作

        /// <summary>
        /// 从数据库获取待发送的PLC命令
        /// </summary>
        /// <param name="count">最大获取数量</param>
        /// <returns>待发送的命令列表</returns>
        public List<PlcCommandQueueItem> GetPendingCommands(int count = 10)
        {
            List<PlcCommandQueueItem> commands = new List<PlcCommandQueueItem>();

            try
            {
                using (SqlConnection connection = new SqlConnection(connectionString))
                {
                    connection.Open();

                    string sql = @"
                        SELECT TOP (@Count) 
                            Id, 
                            RollerLineNo, 
                            RollerSegmentNo, 
                            CommandCode, 
                            Param1, 
                            Param2, 
                            Status,
                            CreateTime
                        FROM PlcCommandQueue 
                        WHERE Status = 'Pending'
                        ORDER BY CreateTime ASC";

                    using (SqlCommand command = new SqlCommand(sql, connection))
                    {
                        command.Parameters.AddWithValue("@Count", count);

                        using (System.Data.SqlClient.SqlDataReader reader = command.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                PlcCommandQueueItem item = new PlcCommandQueueItem
                                {
                                    Id = reader.GetInt64(reader.GetOrdinal("Id")),
                                    RollerLineNo = reader.GetByte(reader.GetOrdinal("RollerLineNo")),
                                    RollerSegmentNo = Convert.ToUInt16(reader.GetInt16(reader.GetOrdinal("RollerSegmentNo"))),
                                    CommandCode = reader.GetByte(reader.GetOrdinal("CommandCode")),
                                    Param1 = Convert.ToUInt16(reader.GetInt16(reader.GetOrdinal("Param1"))),
                                    Param2 = reader.GetByte(reader.GetOrdinal("Param2")),
                                    Status = reader.GetString(reader.GetOrdinal("Status")),
                                    CreateTime = reader.GetDateTime(reader.GetOrdinal("CreateTime"))
                                };
                                commands.Add(item);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Database] 获取待发送命令失败: {ex.Message}");
                throw;
            }

            return commands;
        }

        /// <summary>
        /// 更新命令状态为"发送中"
        /// </summary>
        /// <param name="commandId">命令ID</param>
        /// <returns>是否成功</returns>
        public bool SetCommandSending(long commandId)
        {
            return UpdateCommandStatus(commandId, "Sending");
        }

        /// <summary>
        /// 更新命令状态为"已发送"
        /// </summary>
        /// <param name="commandId">命令ID</param>
        /// <returns>是否成功</returns>
        public bool SetCommandSent(long commandId)
        {
            return UpdateCommandStatus(commandId, "Sent");
        }

        /// <summary>
        /// 更新命令状态为"已完成"
        /// </summary>
        /// <param name="commandId">命令ID</param>
        /// <param name="responseData">响应数据（JSON格式）</param>
        /// <returns>是否成功</returns>
        public bool SetCommandCompleted(long commandId, string responseData)
        {
            try
            {
                using (SqlConnection connection = new SqlConnection(connectionString))
                {
                    connection.Open();

                    string sql = @"
                        UPDATE PlcCommandQueue 
                        SET Status = 'Completed',
                            ResponseData = @ResponseData,
                            CompleteTime = @CompleteTime,
                            UpdateTime = @UpdateTime
                        WHERE Id = @Id";

                    using (SqlCommand command = new SqlCommand(sql, connection))
                    {
                        command.Parameters.AddWithValue("@Id", commandId);
                        command.Parameters.AddWithValue("@ResponseData", (object)responseData ?? DBNull.Value);
                        command.Parameters.AddWithValue("@CompleteTime", DateTime.Now);
                        command.Parameters.AddWithValue("@UpdateTime", DateTime.Now);

                        int rowsAffected = command.ExecuteNonQuery();
                        return rowsAffected > 0;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Database] 更新命令状态失败: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// 更新命令状态为"失败"
        /// </summary>
        /// <param name="commandId">命令ID</param>
        /// <param name="errorMessage">错误信息</param>
        /// <returns>是否成功</returns>
        public bool SetCommandFailed(long commandId, string errorMessage)
        {
            try
            {
                using (SqlConnection connection = new SqlConnection(connectionString))
                {
                    connection.Open();

                    string sql = @"
                        UPDATE PlcCommandQueue 
                        SET Status = 'Failed',
                            ErrorMessage = @ErrorMessage,
                            UpdateTime = @UpdateTime
                        WHERE Id = @Id";

                    using (SqlCommand command = new SqlCommand(sql, connection))
                    {
                        command.Parameters.AddWithValue("@Id", commandId);
                        command.Parameters.AddWithValue("@ErrorMessage", (object)errorMessage ?? DBNull.Value);
                        command.Parameters.AddWithValue("@UpdateTime", DateTime.Now);

                        int rowsAffected = command.ExecuteNonQuery();
                        return rowsAffected > 0;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Database] 更新命令失败状态失败: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// 通用命令状态更新方法
        /// </summary>
        private bool UpdateCommandStatus(long commandId, string status)
        {
            try
            {
                using (SqlConnection connection = new SqlConnection(connectionString))
                {
                    connection.Open();

                    string sql = @"
                        UPDATE PlcCommandQueue 
                        SET Status = @Status,
                            UpdateTime = @UpdateTime
                        WHERE Id = @Id";

                    using (SqlCommand command = new SqlCommand(sql, connection))
                    {
                        command.Parameters.AddWithValue("@Id", commandId);
                        command.Parameters.AddWithValue("@Status", status);
                        command.Parameters.AddWithValue("@UpdateTime", DateTime.Now);

                        int rowsAffected = command.ExecuteNonQuery();
                        return rowsAffected > 0;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Database] 更新命令状态失败: {ex.Message}");
                return false;
            }
        }

        #endregion

        #region 滚筒线状态操作

        /// <summary>
        /// 更新滚筒线状态到数据库
        /// </summary>
        /// <param name="response">PLC响应数据</param>
        public void UpdateRollerStatus(PlcResponse response)
        {
            try
            {
                using (SqlConnection connection = new SqlConnection(connectionString))
                {
                    connection.Open();

                    string sql = @"
                        IF EXISTS (SELECT 1 FROM RollerStatus WHERE RollerSegmentNo = @RollerSegmentNo)
                        BEGIN
                            UPDATE RollerStatus 
                            SET Barcode = @Barcode,
                                LockStatus = @LockStatus,
                                HasPallet = @HasPallet,
                                Weight = @Weight,
                                ErrorCode = @ErrorCode,
                                UpdateTime = @UpdateTime
                            WHERE RollerSegmentNo = @RollerSegmentNo
                        END
                        ELSE
                        BEGIN
                            INSERT INTO RollerStatus 
                                (RollerSegmentNo, Barcode, LockStatus, HasPallet, Weight, ErrorCode, UpdateTime)
                            VALUES 
                                (@RollerSegmentNo, @Barcode, @LockStatus, @HasPallet, @Weight, @ErrorCode, @UpdateTime)
                        END";

                    using (SqlCommand command = new SqlCommand(sql, connection))
                    {
                        command.Parameters.AddWithValue("@RollerSegmentNo", response.RollerSegmentNo);
                        command.Parameters.AddWithValue("@Barcode", response.GetBarcodeString());
                        command.Parameters.AddWithValue("@LockStatus", response.LockStatus);
                        command.Parameters.AddWithValue("@HasPallet", response.HasPallet);
                        command.Parameters.AddWithValue("@Weight", response.Weight);
                        command.Parameters.AddWithValue("@ErrorCode", response.ErrorCode);
                        command.Parameters.AddWithValue("@UpdateTime", DateTime.Now);

                        command.ExecuteNonQuery();
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Database] 更新滚筒线状态失败: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// 获取指定滚筒段的当前状态
        /// </summary>
        /// <param name="rollerSegmentNo">滚筒段号</param>
        /// <returns>滚筒段状态，如果不存在返回null</returns>
        public RollerStatusItem GetRollerStatus(ushort rollerSegmentNo)
        {
            try
            {
                using (SqlConnection connection = new SqlConnection(connectionString))
                {
                    connection.Open();

                    string sql = @"
                        SELECT RollerSegmentNo, Barcode, LockStatus, HasPallet, Weight, ErrorCode, UpdateTime
                        FROM RollerStatus
                        WHERE RollerSegmentNo = @RollerSegmentNo";

                    using (SqlCommand command = new SqlCommand(sql, connection))
                    {
                        command.Parameters.AddWithValue("@RollerSegmentNo", rollerSegmentNo);

                        using (SqlDataReader reader = command.ExecuteReader())
                        {
                            if (reader.Read())
                            {
                                return new RollerStatusItem
                                {
                                    RollerSegmentNo = Convert.ToUInt16(reader.GetInt16(reader.GetOrdinal("RollerSegmentNo"))),
                                    Barcode = reader.GetString(reader.GetOrdinal("Barcode")),
                                    LockStatus = reader.GetByte(reader.GetOrdinal("LockStatus")),
                                    HasPallet = reader.GetByte(reader.GetOrdinal("HasPallet")),
                                    Weight = Convert.ToUInt16(reader.GetInt16(reader.GetOrdinal("Weight"))),
                                    ErrorCode = reader.GetByte(reader.GetOrdinal("ErrorCode")),
                                    UpdateTime = reader.GetDateTime(reader.GetOrdinal("UpdateTime"))
                                };
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Database] 获取滚筒线状态失败: {ex.Message}");
                throw;
            }

            return null;
        }

        #endregion

        #region 测试数据操作

        /// <summary>
        /// 插入测试命令到数据库
        /// </summary>
        /// <param name="rollerLineNo">滚筒线号</param>
        /// <param name="rollerSegmentNo">滚筒段号</param>
        /// <param name="commandCode">命令码</param>
        /// <param name="param1">参数1</param>
        /// <param name="param2">参数2</param>
        public void InsertTestCommand(byte rollerLineNo, ushort rollerSegmentNo, byte commandCode, ushort param1, byte param2)
        {
            try
            {
                using (SqlConnection connection = new SqlConnection(connectionString))
                {
                    connection.Open();

                    string sql = @"
                        INSERT INTO PlcCommandQueue 
                            (RollerLineNo, RollerSegmentNo, CommandCode, Param1, Param2, Status, CreateTime, UpdateTime)
                        VALUES 
                            (@RollerLineNo, @RollerSegmentNo, @CommandCode, @Param1, @Param2, 'Pending', @CreateTime, @CreateTime)";

                    using (SqlCommand command = new SqlCommand(sql, connection))
                    {
                        command.Parameters.AddWithValue("@RollerLineNo", rollerLineNo);
                        command.Parameters.AddWithValue("@RollerSegmentNo", rollerSegmentNo);
                        command.Parameters.AddWithValue("@CommandCode", commandCode);
                        command.Parameters.AddWithValue("@Param1", param1);
                        command.Parameters.AddWithValue("@Param2", param2);
                        command.Parameters.AddWithValue("@CreateTime", DateTime.Now);

                        command.ExecuteNonQuery();
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Database] 插入测试命令失败: {ex.Message}");
                throw;
            }
        }

        #endregion
    }

    #region 数据模型类

    /// <summary>
    /// PLC命令队列项
    /// </summary>
    public class PlcCommandQueueItem
    {
        public long Id { get; set; }
        public byte RollerLineNo { get; set; }
        public ushort RollerSegmentNo { get; set; }
        public byte CommandCode { get; set; }
        public ushort Param1 { get; set; }
        public byte Param2 { get; set; }
        public string Status { get; set; }
        public DateTime CreateTime { get; set; }
    }

    /// <summary>
    /// 滚筒状态项
    /// </summary>
    public class RollerStatusItem
    {
        public ushort RollerSegmentNo { get; set; }
        public string Barcode { get; set; }
        public byte LockStatus { get; set; }
        public byte HasPallet { get; set; }
        public ushort Weight { get; set; }
        public byte ErrorCode { get; set; }
        public DateTime UpdateTime { get; set; }
    }

    #endregion
}
