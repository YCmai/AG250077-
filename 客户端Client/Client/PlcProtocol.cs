using System;
using System.Text;

namespace Service
{
    /// <summary>
    /// PLC通信协议常量定义
    /// </summary>
    public static class PlcProtocolConstants
    {
        /// <summary>
        /// 报文开始符：0x55AA
        /// </summary>
        public const ushort START_CHAR = 0x55AA;

        /// <summary>
        /// 发送方标识：RCS（客户端）
        /// </summary>
        public const byte SENDER_RCS = 0x01;

        /// <summary>
        /// 发送方标识：PLC（服务端）
        /// </summary>
        public const byte SENDER_PLC = 0x02;

        /// <summary>
        /// 接收方标识：RCS（客户端）
        /// </summary>
        public const byte RECEIVER_RCS = 0x01;

        /// <summary>
        /// 接收方标识：PLC（服务端）
        /// </summary>
        public const byte RECEIVER_PLC = 0x02;

        /// <summary>
        /// 命令码：查询指定滚筒段
        /// </summary>
        public const byte CMD_QUERY_ROLLER_SEGMENT = 0x03;

        /// <summary>
        /// 命令码：锁定指定滚筒段
        /// </summary>
        public const byte CMD_LOCK_ROLLER_SEGMENT = 0x05;

        /// <summary>
        /// 命令码：下发滚筒目的段
        /// </summary>
        public const byte CMD_SET_DESTINATION_ROLLER_SEGMENT = 0x07;

        /// <summary>
        /// 错误码：正常
        /// </summary>
        public const byte ERROR_OK = 0x00;

        /// <summary>
        /// 错误码：扫不到码
        /// </summary>
        public const byte ERROR_NO_BARCODE = 0x01;

        /// <summary>
        /// 错误码：外形检查失败
        /// </summary>
        public const byte ERROR_SHAPE_CHECK_FAILED = 0x02;

        /// <summary>
        /// 错误码：超重
        /// </summary>
        public const byte ERROR_OVERWEIGHT = 0x03;

        /// <summary>
        /// RCS命令报文长度（固定12字节）
        /// </summary>
        public const int RCS_COMMAND_LENGTH = 12;

        /// <summary>
        /// PLC响应报文长度（固定36字节）
        /// </summary>
        public const int PLC_RESPONSE_LENGTH = 36;

        /// <summary>
        /// 条码号长度（7字节）
        /// </summary>
        public const int BARCODE_LENGTH = 7;
    }

    /// <summary>
    /// RCS发送给PLC的命令报文基类
    /// 报文结构：开始符(2) + 发送方(1) + 接收方(1) + 命令码(1) + 参数1(2) + 参数2(2) + 保留1(1) + 保留2(2) = 12字节
    /// </summary>
    public abstract class RcsCommandBase
    {
        /// <summary>
        /// 开始符：0x55AA
        /// </summary>
        public ushort StartChar { get; set; }

        /// <summary>
        /// 发送方：0x01 (RCS)
        /// </summary>
        public byte SenderId { get; set; }

        /// <summary>
        /// 接收方：0x02 (PLC)
        /// </summary>
        public byte ReceiverId { get; set; }

        /// <summary>
        /// 命令码
        /// </summary>
        public byte CommandCode { get; set; }

        /// <summary>
        /// 参数1（2字节）
        /// </summary>
        public ushort Param1 { get; set; }

        /// <summary>
        /// 参数2（2字节）
        /// </summary>
        public ushort Param2 { get; set; }

        /// <summary>
        /// 保留字段1（1字节）
        /// </summary>
        public byte Reserved1 { get; set; }

        /// <summary>
        /// 保留字段2（2字节）
        /// </summary>
        public ushort Reserved2 { get; set; }

        /// <summary>
        /// 构造函数：初始化通用字段
        /// </summary>
        /// <param name="commandCode">命令码</param>
        protected RcsCommandBase(byte commandCode)
        {
            StartChar = PlcProtocolConstants.START_CHAR;
            SenderId = PlcProtocolConstants.SENDER_RCS;
            ReceiverId = PlcProtocolConstants.RECEIVER_PLC;
            CommandCode = commandCode;
            Reserved1 = 0x00;
            Reserved2 = 0x0000;
        }

        /// <summary>
        /// 将命令对象转换为字节数组
        /// 注意：使用大端序（Big Endian）进行转换
        /// </summary>
        /// <returns>字节数组</returns>
        public byte[] ToBytes()
        {
            byte[] buffer = new byte[PlcProtocolConstants.RCS_COMMAND_LENGTH];
            int offset = 0;

            // 开始符 (2字节) - 大端序
            ByteOrderHelper.ToBigEndianBytes(StartChar).CopyTo(buffer, offset);
            offset += 2;

            // 发送方 (1字节)
            buffer[offset++] = SenderId;

            // 接收方 (1字节)
            buffer[offset++] = ReceiverId;

            // 命令码 (1字节)
            buffer[offset++] = CommandCode;

            // 参数1 (2字节) - 大端序
            ByteOrderHelper.ToBigEndianBytes(Param1).CopyTo(buffer, offset);
            offset += 2;

            // 参数2 (2字节) - 大端序
            ByteOrderHelper.ToBigEndianBytes(Param2).CopyTo(buffer, offset);
            offset += 2;

            // 保留字段1 (1字节)
            buffer[offset++] = Reserved1;

            // 保留字段2 (2字节) - 大端序
            ByteOrderHelper.ToBigEndianBytes(Reserved2).CopyTo(buffer, offset);
            offset += 2;

            return buffer;
        }

        /// <summary>
        /// 获取16进制字符串表示（用于日志输出）
        /// </summary>
        /// <returns>16进制字符串</returns>
        public string ToHexString()
        {
            byte[] bytes = ToBytes();
            return BitConverter.ToString(bytes).Replace("-", " ");
        }
    }

    /// <summary>
    /// RCS命令：查询指定滚筒段
    /// 命令码：0x03
    /// 参数1：滚筒段号（2字节）
    /// 参数2：0x0000（固定值）
    /// </summary>
    public class RcsQueryRollerSegmentCommand : RcsCommandBase
    {
        /// <summary>
        /// 构造函数：创建查询指定滚筒段的命令
        /// </summary>
        /// <param name="rollerSegmentNo">滚筒段号</param>
        public RcsQueryRollerSegmentCommand(ushort rollerSegmentNo) : base(PlcProtocolConstants.CMD_QUERY_ROLLER_SEGMENT)
        {
            Param1 = rollerSegmentNo;
            Param2 = 0x0000;
        }

        /// <summary>
        /// 获取命令描述
        /// </summary>
        /// <returns>命令描述</returns>
        public override string ToString()
        {
            return $"查询滚筒段 [段号: {Param1}]";
        }
    }

    /// <summary>
    /// RCS命令：锁定指定滚筒段
    /// 命令码：0x05
    /// 参数1：滚筒段号（2字节）
    /// 参数2：0x0000解锁 / 0x0001锁定
    /// </summary>
    public class RcsLockRollerSegmentCommand : RcsCommandBase
    {
        /// <summary>
        /// 是否锁定
        /// </summary>
        public bool IsLocked { get; set; }

        /// <summary>
        /// 构造函数：创建锁定/解锁滚筒段的命令
        /// </summary>
        /// <param name="rollerSegmentNo">滚筒段号</param>
        /// <param name="isLocked">true=锁定，false=解锁</param>
        public RcsLockRollerSegmentCommand(ushort rollerSegmentNo, bool isLocked) 
            : base(PlcProtocolConstants.CMD_LOCK_ROLLER_SEGMENT)
        {
            Param1 = rollerSegmentNo;
            Param2 = isLocked ? (ushort)0x0001 : (ushort)0x0000;
            IsLocked = isLocked;
        }

        /// <summary>
        /// 获取命令描述
        /// </summary>
        /// <returns>命令描述</returns>
        public override string ToString()
        {
            return $"{(IsLocked ? "锁定" : "解锁")}滚筒段 [段号: {Param1}]";
        }
    }

    /// <summary>
    /// RCS命令：下发滚筒目的段
    /// 命令码：0x07
    /// 参数1：当前滚筒段号（2字节）
    /// 参数2：目的滚动段号（2字节）
    /// </summary>
    public class RcsSetDestinationRollerSegmentCommand : RcsCommandBase
    {
        /// <summary>
        /// 当前滚筒段号
        /// </summary>
        public ushort CurrentRollerSegmentNo { get; set; }

        /// <summary>
        /// 目的滚动段号
        /// </summary>
        public ushort DestinationRollerSegmentNo { get; set; }

        /// <summary>
        /// 构造函数：创建下发滚筒目的段的命令
        /// </summary>
        /// <param name="currentRollerSegmentNo">当前滚筒段号</param>
        /// <param name="destinationRollerSegmentNo">目的滚动段号</param>
        public RcsSetDestinationRollerSegmentCommand(ushort currentRollerSegmentNo, ushort destinationRollerSegmentNo) 
            : base(PlcProtocolConstants.CMD_SET_DESTINATION_ROLLER_SEGMENT)
        {
            Param1 = currentRollerSegmentNo;
            Param2 = destinationRollerSegmentNo;
            CurrentRollerSegmentNo = currentRollerSegmentNo;
            DestinationRollerSegmentNo = destinationRollerSegmentNo;
        }

        /// <summary>
        /// 获取命令描述
        /// </summary>
        /// <returns>命令描述</returns>
        public override string ToString()
        {
            return $"设置滚筒目的段 [当前: {CurrentRollerSegmentNo}, 目标: {DestinationRollerSegmentNo}]";
        }
    }

    /// <summary>
    /// RCS通用命令类 - 支持任意命令码和参数
    /// 用于动态命令码场景（不同滚筒线可能有不同的命令码）
    /// </summary>
    public class RcsCustomCommand : RcsCommandBase
    {
        /// <summary>
        /// 滚筒线号
        /// </summary>
        public byte RollerLineNo { get; set; }

        /// <summary>
        /// 构造函数：创建自定义命令
        /// </summary>
        /// <param name="commandCode">命令码</param>
        /// <param name="param1">参数1</param>
        /// <param name="param2">参数2</param>
        /// <param name="rollerLineNo">滚筒线号（可选）</param>
        public RcsCustomCommand(byte commandCode, ushort param1, ushort param2, byte rollerLineNo = 0)
            : base(commandCode)
        {
            Param1 = param1;
            Param2 = param2;
            RollerLineNo = rollerLineNo;
        }

        /// <summary>
        /// 获取命令描述
        /// </summary>
        /// <returns>命令描述</returns>
        public override string ToString()
        {
            return $"自定义命令 [线号: {RollerLineNo}, 命令码: {CommandCode:X2}, 参数1: {Param1}, 参数2: {Param2}]";
        }
    }

    /// <summary>
    /// PLC响应报文结构
    /// 报文长度：开始符(2) + 发送方(1) + 接收方(1) + 命令码(1) + 滚筒段号(2) + 条码号(7) + 锁定状态(1) + 是否有栈板(1) + 重量(2) + 错误码(1) + 货物条码号(14) + 保留1(1) + 保留2(2) = 36字节
    /// </summary>
    public class PlcResponse
    {
        /// <summary>
        /// 开始符：0x55AA
        /// </summary>
        public ushort StartChar { get; set; }

        /// <summary>
        /// 发送方：0x02 (PLC)
        /// </summary>
        public byte SenderId { get; set; }

        /// <summary>
        /// 接收方：0x01 (RCS)
        /// </summary>
        public byte ReceiverId { get; set; }

        /// <summary>
        /// 命令码（与RCS请求的命令码相同）
        /// </summary>
        public byte CommandCode { get; set; }

        /// <summary>
        /// 滚筒段号（2字节）
        /// </summary>
        public ushort RollerSegmentNo { get; set; }

        /// <summary>
        /// 条码号（7字节，当前栈板码）
        /// </summary>
        public byte[] Barcode { get; set; }

        /// <summary>
        /// 锁定状态（1字节）：0x00解锁 / 0x01锁定
        /// </summary>
        public byte LockStatus { get; set; }

        /// <summary>
        /// 是否有栈板（1字节）：0x00无 / 0x01有
        /// </summary>
        public byte HasPallet { get; set; }

        /// <summary>
        /// 重量（2字节，uint16，单位：kg）
        /// </summary>
        public ushort Weight { get; set; }

        /// <summary>
        /// 错误码（1字节）
        /// </summary>
        public byte ErrorCode { get; set; }

        /// <summary>
        /// 货物条码号（14字节）
        /// </summary>
        public string CargoBarcode { get; set; }

        /// <summary>
        /// 保留字段1（1字节）
        /// </summary>
        public byte Reserved1 { get; set; }

        /// <summary>
        /// 保留字段2（2字节）
        /// </summary>
        public ushort Reserved2 { get; set; }

        /// <summary>
        /// 默认构造函数
        /// </summary>
        public PlcResponse()
        {
            Barcode = new byte[PlcProtocolConstants.BARCODE_LENGTH];
            CargoBarcode = "";
        }

        /// <summary>
        /// 构造函数：从字节数组解析PLC响应报文
        /// </summary>
        /// <param name="buffer">字节数组（必须是36字节）</param>
        /// <exception cref="ArgumentException">当buffer长度不足36字节时抛出</exception>
        public PlcResponse(byte[] buffer)
        {
            if (buffer == null || buffer.Length < PlcProtocolConstants.PLC_RESPONSE_LENGTH)
            {
                throw new ArgumentException($"PLC响应报文长度错误，期望{PlcProtocolConstants.PLC_RESPONSE_LENGTH}字节，实际{buffer?.Length ?? 0}字节");
            }

            int offset = 0;
            
            // 添加调试日志
            string debugInfo = $"解析PLC响应报文，原始数据: {BitConverter.ToString(buffer).Replace("-", " ")}\n";

            try
            {
                // 开始符 (2字节) - 大端序
                StartChar = ByteOrderHelper.ToUInt16BigEndian(buffer, offset);
                debugInfo += $"StartChar (offset {offset}): {BitConverter.ToString(buffer, offset, 2)} = 0x{StartChar:X4}\n";
                offset += 2;

                // 发送方 (1字节)
                SenderId = buffer[offset];
                debugInfo += $"SenderId (offset {offset}): 0x{SenderId:X2}\n";
                offset++;

                // 接收方 (1字节)
                ReceiverId = buffer[offset];
                debugInfo += $"ReceiverId (offset {offset}): 0x{ReceiverId:X2}\n";
                offset++;

                // 命令码 (1字节)
                CommandCode = buffer[offset];
                debugInfo += $"CommandCode (offset {offset}): 0x{CommandCode:X2}\n";
                offset++;

                // 滚筒段号 (2字节) - 大端序
                if (offset + 2 > buffer.Length)
                {
                    throw new ArgumentException($"读取RollerSegmentNo时超出缓冲区范围，offset={offset}, buffer.Length={buffer.Length}");
                }
                RollerSegmentNo = ByteOrderHelper.ToUInt16BigEndian(buffer, offset);
                debugInfo += $"RollerSegmentNo (offset {offset}): {BitConverter.ToString(buffer, offset, 2)} = {RollerSegmentNo}\n";
                offset += 2;

                // 条码号 (7字节)
                if (offset + PlcProtocolConstants.BARCODE_LENGTH > buffer.Length)
                {
                    throw new ArgumentException($"读取Barcode时超出缓冲区范围，offset={offset}, buffer.Length={buffer.Length}");
                }
                Barcode = new byte[PlcProtocolConstants.BARCODE_LENGTH];
                Array.Copy(buffer, offset, Barcode, 0, PlcProtocolConstants.BARCODE_LENGTH);
                debugInfo += $"Barcode (offset {offset}): {BitConverter.ToString(buffer, offset, PlcProtocolConstants.BARCODE_LENGTH)}\n";
                offset += PlcProtocolConstants.BARCODE_LENGTH;

                // 锁定状态 (1字节)
                LockStatus = buffer[offset];
                debugInfo += $"LockStatus (offset {offset}): 0x{LockStatus:X2}\n";
                offset++;

                // 是否有栈板 (1字节)
                HasPallet = buffer[offset];
                debugInfo += $"HasPallet (offset {offset}): 0x{HasPallet:X2}\n";
                offset++;

                // 重量 (2字节) - 大端序
                if (offset + 2 > buffer.Length)
                {
                    throw new ArgumentException($"读取Weight时超出缓冲区范围，offset={offset}, buffer.Length={buffer.Length}");
                }
                Weight = ByteOrderHelper.ToUInt16BigEndian(buffer, offset);
                debugInfo += $"Weight (offset {offset}): {BitConverter.ToString(buffer, offset, 2)} = {Weight}\n";
                offset += 2;

                // 错误码 (1字节)
                ErrorCode = buffer[offset];
                debugInfo += $"ErrorCode (offset {offset}): 0x{ErrorCode:X2}\n";
                offset++;

                // 货物条码号 (14字节)
                if (offset + 14 > buffer.Length)
                {
                    throw new ArgumentException($"读取CargoBarcode时超出缓冲区范围，offset={offset}, buffer.Length={buffer.Length}");
                }
                byte[] cargoBytes = new byte[14];
                Array.Copy(buffer, offset, cargoBytes, 0, 14);
                CargoBarcode = Encoding.ASCII.GetString(cargoBytes).TrimEnd('\0');
                debugInfo += $"CargoBarcode (offset {offset}): {BitConverter.ToString(buffer, offset, 14)} = {CargoBarcode}\n";
                offset += 14;

                // 保留字段1 (1字节)
                Reserved1 = buffer[offset];
                debugInfo += $"Reserved1 (offset {offset}): 0x{Reserved1:X2}\n";
                offset++;

                // 保留字段2 (2字节) - 大端序
                if (offset + 2 > buffer.Length)
                {
                    throw new ArgumentException($"读取Reserved2时超出缓冲区范围，offset={offset}, buffer.Length={buffer.Length}");
                }
                Reserved2 = ByteOrderHelper.ToUInt16BigEndian(buffer, offset);
                debugInfo += $"Reserved2 (offset {offset}): {BitConverter.ToString(buffer, offset, 2)} = {Reserved2}\n";
                offset += 2;
                
                // 输出调试信息
                System.Diagnostics.Debug.WriteLine(debugInfo);
            }
            catch (Exception ex)
            {
                // 重新抛出包含调试信息的异常
                throw new Exception($"解析PLC响应报文失败，详细调试信息:\n{debugInfo}\n异常: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// 获取条码字符串（假设为ASCII编码）
        /// </summary>
        /// <returns>条码字符串</returns>
        public string GetBarcodeString()
        {
            // 去除末尾的空字符
            string barcode = Encoding.ASCII.GetString(Barcode).TrimEnd('\0');
            return barcode;
        }

        /// <summary>
        /// 获取锁定状态描述
        /// </summary>
        /// <returns>锁定状态描述</returns>
        public string GetLockStatusString()
        {
            switch (LockStatus)
            {
                case 0x00:
                    return "解锁";
                case 0x01:
                    return "锁定";
                default:
                    return $"未知({LockStatus:X2})";
            }
        }

        /// <summary>
        /// 获取是否有栈板描述
        /// </summary>
        /// <returns>是否有栈板描述</returns>
        public string GetHasPalletString()
        {
            switch (HasPallet)
            {
                case 0x00:
                    return "无栈板";
                case 0x01:
                    return "有栈板";
                default:
                    return $"未知({HasPallet:X2})";
            }
        }

        /// <summary>
        /// 获取错误信息描述
        /// </summary>
        /// <returns>错误信息描述</returns>
        public string GetErrorMessage()
        {
            switch (ErrorCode)
            {
                case PlcProtocolConstants.ERROR_OK:
                    return "正常";
                case PlcProtocolConstants.ERROR_NO_BARCODE:
                    return "扫不到码";
                case PlcProtocolConstants.ERROR_SHAPE_CHECK_FAILED:
                    return "外形检查失败";
                case PlcProtocolConstants.ERROR_OVERWEIGHT:
                    return "超重";
                default:
                    return $"未知错误码({ErrorCode:X2})";
            }
        }

        /// <summary>
        /// 检查响应是否成功（错误码为0x00）
        /// </summary>
        /// <returns>true=成功，false=失败</returns>
        public bool IsSuccess()
        {
            return ErrorCode == PlcProtocolConstants.ERROR_OK;
        }

        /// <summary>
        /// 获取16进制字符串表示（用于日志输出）
        /// </summary>
        /// <returns>16进制字符串</returns>
        public string ToHexString()
        {
            byte[] buffer = new byte[PlcProtocolConstants.PLC_RESPONSE_LENGTH];
            int offset = 0;

            // 开始符 (2字节) - 大端序
            ByteOrderHelper.ToBigEndianBytes(StartChar).CopyTo(buffer, offset);
            offset += 2;
            buffer[offset++] = SenderId;
            buffer[offset++] = ReceiverId;
            buffer[offset++] = CommandCode;
            // 滚筒段号 (2字节) - 大端序
            ByteOrderHelper.ToBigEndianBytes(RollerSegmentNo).CopyTo(buffer, offset);
            offset += 2;
            Array.Copy(Barcode, 0, buffer, offset, PlcProtocolConstants.BARCODE_LENGTH);
            offset += PlcProtocolConstants.BARCODE_LENGTH;
            buffer[offset++] = LockStatus;
            buffer[offset++] = HasPallet;
            // 重量 (2字节) - 大端序
            ByteOrderHelper.ToBigEndianBytes(Weight).CopyTo(buffer, offset);
            offset += 2;
            buffer[offset++] = ErrorCode;
            // 货物条码号 (14字节)
            byte[] cargoBytes = Encoding.ASCII.GetBytes(CargoBarcode.PadRight(14, '\0'));
            Array.Copy(cargoBytes, 0, buffer, offset, 14);
            offset += 14;
            buffer[offset++] = Reserved1;
            // 保留字段2 (2字节) - 大端序
            ByteOrderHelper.ToBigEndianBytes(Reserved2).CopyTo(buffer, offset);

            return BitConverter.ToString(buffer).Replace("-", " ");
        }

        /// <summary>
        /// 获取详细的响应信息（用于日志输出）
        /// </summary>
        /// <returns>响应信息</returns>
        public override string ToString()
        {
            return $"PLC响应 [命令码: {CommandCode:X2}, 段号: {RollerSegmentNo}, 条码: {GetBarcodeString()}, " +
                   $"锁定: {GetLockStatusString()}, 栈板: {GetHasPalletString()}, 重量: {Weight}kg, " +
                   $"错误码: {GetErrorMessage()}, 货物条码: {CargoBarcode}]";
        }
    }

    /// <summary>
    /// 字节序转换工具类
    /// </summary>
    public static class ByteOrderHelper
    {
        /// <summary>
        /// 将ushort转换为大端序字节数组
        /// </summary>
        /// <param name="value">要转换的值</param>
        /// <returns>大端序字节数组</returns>
        public static byte[] ToBigEndianBytes(ushort value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            if (BitConverter.IsLittleEndian)
            {
                Array.Reverse(bytes);
            }
            return bytes;
        }

        /// <summary>
        /// 从大端序字节数组转换为ushort
        /// </summary>
        /// <param name="bytes">字节数组</param>
        /// <param name="offset">偏移量</param>
        /// <returns>转换后的ushort值</returns>
        public static ushort ToUInt16BigEndian(byte[] bytes, int offset)
        {
            if (BitConverter.IsLittleEndian)
            {
                // 如果是小端序系统，需要反转字节
                byte[] tempBytes = new byte[2];
                tempBytes[0] = bytes[offset + 1];
                tempBytes[1] = bytes[offset];
                return BitConverter.ToUInt16(tempBytes, 0);
            }
            else
            {
                return BitConverter.ToUInt16(bytes, offset);
            }
        }
    }

    /// <summary>
    /// 报文解析工具类
    /// </summary>
    public static class MessageParser
    {
        /// <summary>
        /// 从接收到的字节数组中查找并解析一个完整的PLC响应报文
        /// </summary>
        /// <param name="buffer">接收缓冲区</param>
        /// <param name="bytesReceived">实际接收的字节数</param>
        /// <param name="response">解析出的PLC响应对象</param>
        /// <returns>是否成功解析出完整报文</returns>
        public static bool TryParsePlcResponse(byte[] buffer, int bytesReceived, out PlcResponse response)
        {
            response = null;

            // 检查是否至少有一个完整报文的长度
            if (bytesReceived < PlcProtocolConstants.PLC_RESPONSE_LENGTH)
            {
                return false;
            }

            // 查找开始符 0x55AA
            for (int i = 0; i <= bytesReceived - PlcProtocolConstants.PLC_RESPONSE_LENGTH; i++)
            {
                // 检查开始符（使用大端序）
                ushort startChar = ByteOrderHelper.ToUInt16BigEndian(buffer, i);
                
                if (startChar == PlcProtocolConstants.START_CHAR)
                {
                    // 找到开始符，尝试解析报文
                    try
                    {
                        byte[] messageBuffer = new byte[PlcProtocolConstants.PLC_RESPONSE_LENGTH];
                        Array.Copy(buffer, i, messageBuffer, 0, PlcProtocolConstants.PLC_RESPONSE_LENGTH);
                        
                        response = new PlcResponse(messageBuffer);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        // 解析失败，记录详细错误信息
                        System.Diagnostics.Debug.WriteLine($"解析失败，偏移量={i}，错误={ex.Message}");
                        System.Diagnostics.Debug.WriteLine($"原始数据: {BitConverter.ToString(buffer, i, Math.Min(PlcProtocolConstants.PLC_RESPONSE_LENGTH, buffer.Length - i)).Replace("-", " ")}");
                        // 继续查找下一个开始符
                        continue;
                    }
                }
            }

            return false;
        }
    }
}
