using System;
using System.Text;

namespace Service
{
    /// <summary>
    /// PLC通信协议常量定义
    /// </summary>
    public static class PlcProtocolConstants
    {
        public const ushort START_CHAR = 0x55AA;
        public const byte SENDER_RCS = 0x01;
        public const byte SENDER_PLC = 0x02;
        public const byte RECEIVER_RCS = 0x01;
        public const byte RECEIVER_PLC = 0x02;
        public const byte CMD_QUERY_ROLLER_SEGMENT = 0x03;
        public const byte CMD_LOCK_ROLLER_SEGMENT = 0x05;
        public const byte CMD_SET_DESTINATION_ROLLER_SEGMENT = 0x07;
        public const byte ERROR_OK = 0x00;
        public const byte ERROR_NO_BARCODE = 0x01;
        public const byte ERROR_SHAPE_CHECK_FAILED = 0x02;
        public const byte ERROR_OVERWEIGHT = 0x03;
        public const int RCS_COMMAND_LENGTH = 12;
        public const int PLC_RESPONSE_LENGTH = 22;
        public const int BARCODE_LENGTH = 7;
    }

    /// <summary>
    /// RCS发送给PLC的命令报文基类
    /// </summary>
    public abstract class RcsCommandBase
    {
        public ushort StartChar { get; set; }
        public byte SenderId { get; set; }
        public byte ReceiverId { get; set; }
        public byte CommandCode { get; set; }
        public ushort Param1 { get; set; }
        public ushort Param2 { get; set; }
        public byte Reserved1 { get; set; }
        public ushort Reserved2 { get; set; }

        protected RcsCommandBase(byte commandCode)
        {
            StartChar = PlcProtocolConstants.START_CHAR;
            SenderId = PlcProtocolConstants.SENDER_RCS;
            ReceiverId = PlcProtocolConstants.RECEIVER_PLC;
            CommandCode = commandCode;
            Reserved1 = 0x00;
            Reserved2 = 0x0000;
        }

        public byte[] ToBytes()
        {
            byte[] buffer = new byte[PlcProtocolConstants.RCS_COMMAND_LENGTH];
            int offset = 0;

            // 开始符 (2字节) - 大端序
            ByteOrderHelper.ToBigEndianBytes(StartChar).CopyTo(buffer, offset); offset += 2;
            buffer[offset++] = SenderId;
            buffer[offset++] = ReceiverId;
            buffer[offset++] = CommandCode;
            // 参数1 (2字节) - 大端序
            ByteOrderHelper.ToBigEndianBytes(Param1).CopyTo(buffer, offset); offset += 2;
            // 参数2 (2字节) - 大端序
            ByteOrderHelper.ToBigEndianBytes(Param2).CopyTo(buffer, offset); offset += 2;
            buffer[offset++] = Reserved1;
            // 保留字段2 (2字节) - 大端序
            ByteOrderHelper.ToBigEndianBytes(Reserved2).CopyTo(buffer, offset);

            return buffer;
        }
    }

    /// <summary>
    /// RCS命令：查询指定滚筒段
    /// </summary>
    public class RcsQueryRollerSegmentCommand : RcsCommandBase
    {
        public RcsQueryRollerSegmentCommand(ushort rollerSegmentNo) : base(PlcProtocolConstants.CMD_QUERY_ROLLER_SEGMENT)
        {
            Param1 = rollerSegmentNo;
            Param2 = 0x0000;
        }

        public override string ToString()
        {
            return $"查询滚筒段 [段号: {Param1}]";
        }
    }

    /// <summary>
    /// RCS命令：锁定指定滚筒段
    /// </summary>
    public class RcsLockRollerSegmentCommand : RcsCommandBase
    {
        public bool IsLocked { get; set; }

        public RcsLockRollerSegmentCommand(ushort rollerSegmentNo, bool isLocked) : base(PlcProtocolConstants.CMD_LOCK_ROLLER_SEGMENT)
        {
            Param1 = rollerSegmentNo;
            Param2 = isLocked ? (ushort)0x0001 : (ushort)0x0000;
            IsLocked = isLocked;
        }

        public override string ToString()
        {
            return $"{(IsLocked ? "锁定" : "解锁")}滚筒段 [段号: {Param1}]";
        }
    }

    /// <summary>
    /// RCS命令：下发滚筒目的段
    /// </summary>
    public class RcsSetDestinationRollerSegmentCommand : RcsCommandBase
    {
        public ushort CurrentRollerSegmentNo { get; set; }
        public ushort DestinationRollerSegmentNo { get; set; }

        public RcsSetDestinationRollerSegmentCommand(ushort currentRollerSegmentNo, ushort destinationRollerSegmentNo) : base(PlcProtocolConstants.CMD_SET_DESTINATION_ROLLER_SEGMENT)
        {
            Param1 = currentRollerSegmentNo;
            Param2 = destinationRollerSegmentNo;
            CurrentRollerSegmentNo = currentRollerSegmentNo;
            DestinationRollerSegmentNo = destinationRollerSegmentNo;
        }

        public override string ToString()
        {
            return $"设置滚筒目的段 [当前: {CurrentRollerSegmentNo}, 目标: {DestinationRollerSegmentNo}]";
        }
    }

    /// <summary>
    /// PLC响应报文结构
    /// </summary>
    public class PlcResponse
    {
        public ushort StartChar { get; set; }
        public byte SenderId { get; set; }
        public byte ReceiverId { get; set; }
        public byte CommandCode { get; set; }
        public ushort RollerSegmentNo { get; set; }
        public byte[] Barcode { get; set; }
        public byte LockStatus { get; set; }
        public byte HasPallet { get; set; }
        public ushort Weight { get; set; }
        public byte ErrorCode { get; set; }
        public byte Reserved1 { get; set; }
        public ushort Reserved2 { get; set; }

        public string CargoBarcode {  get; set; }

        public PlcResponse()
        {
            Barcode = new byte[PlcProtocolConstants.BARCODE_LENGTH];
        }

        public PlcResponse(byte[] buffer)
        {
            if (buffer == null || buffer.Length < PlcProtocolConstants.PLC_RESPONSE_LENGTH)
            {
                throw new ArgumentException($"PLC响应报文长度错误");
            }

            int offset = 0;
            // 开始符 (2字节) - 大端序
            StartChar = ByteOrderHelper.ToUInt16BigEndian(buffer, offset); offset += 2;
            SenderId = buffer[offset++];
            ReceiverId = buffer[offset++];
            CommandCode = buffer[offset++];
            // 滚筒段号 (2字节) - 大端序
            RollerSegmentNo = ByteOrderHelper.ToUInt16BigEndian(buffer, offset); offset += 2;
            Barcode = new byte[PlcProtocolConstants.BARCODE_LENGTH];
            Array.Copy(buffer, offset, Barcode, 0, PlcProtocolConstants.BARCODE_LENGTH);
            offset += PlcProtocolConstants.BARCODE_LENGTH;
            LockStatus = buffer[offset++];
            HasPallet = buffer[offset++];
            // 重量 (2字节) - 大端序
            Weight = ByteOrderHelper.ToUInt16BigEndian(buffer, offset); offset += 2;
            ErrorCode = buffer[offset++];
            Reserved1 = buffer[offset++];
            // 保留字段2 (2字节) - 大端序
            Reserved2 = ByteOrderHelper.ToUInt16BigEndian(buffer, offset);
        }

        public string GetBarcodeString()
        {
            return Encoding.ASCII.GetString(Barcode).TrimEnd('\0');
        }

        public string GetLockStatusString()
        {
            return LockStatus == 0x00 ? "解锁" : LockStatus == 0x01 ? "锁定" : $"未知({LockStatus:X2})";
        }

        public string GetHasPalletString()
        {
            return HasPallet == 0x00 ? "无栈板" : HasPallet == 0x01 ? "有栈板" : $"未知({HasPallet:X2})";
        }

        public string GetErrorMessage()
        {
            switch (ErrorCode)
            {
                case PlcProtocolConstants.ERROR_OK: return "正常";
                case PlcProtocolConstants.ERROR_NO_BARCODE: return "扫不到码";
                case PlcProtocolConstants.ERROR_SHAPE_CHECK_FAILED: return "外形检查失败";
                case PlcProtocolConstants.ERROR_OVERWEIGHT: return "超重";
                default: return $"未知错误码({ErrorCode:X2})";
            }
        }

        public bool IsSuccess()
        {
            return ErrorCode == PlcProtocolConstants.ERROR_OK;
        }

        public override string ToString()
        {
            return $"PLC响应 [命令码: {CommandCode:X2}, 段号: {RollerSegmentNo}, 条码: {GetBarcodeString()}, " +
                   $"锁定: {GetLockStatusString()}, 栈板: {GetHasPalletString()}, 重量: {Weight}kg, " +
                   $"错误码: {GetErrorMessage()}]";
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
        public static bool TryParsePlcResponse(byte[] buffer, int bytesReceived, out PlcResponse response)
        {
            response = null;

            if (bytesReceived < PlcProtocolConstants.PLC_RESPONSE_LENGTH)
            {
                return false;
            }

            for (int i = 0; i <= bytesReceived - PlcProtocolConstants.PLC_RESPONSE_LENGTH; i++)
            {
                // 检查开始符（使用大端序）
                ushort startChar = ByteOrderHelper.ToUInt16BigEndian(buffer, i);

                if (startChar == PlcProtocolConstants.START_CHAR)
                {
                    try
                    {
                        byte[] messageBuffer = new byte[PlcProtocolConstants.PLC_RESPONSE_LENGTH];
                        Array.Copy(buffer, i, messageBuffer, 0, PlcProtocolConstants.PLC_RESPONSE_LENGTH);
                        response = new PlcResponse(messageBuffer);
                        return true;
                    }
                    catch
                    {
                        continue;
                    }
                }
            }

            return false;
        }
    }
}
