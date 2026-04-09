using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Service
{
    public partial class Form1 : Form
    {
        private Socket socketWatch = null;
        private Thread threadWatch = null;
        private Socket socConnection = null;
        private Dictionary<ushort, MockRollerData> mockData = new Dictionary<ushort, MockRollerData>();

        public Form1()
        {
            InitializeComponent();
            TextBox.CheckForIllegalCrossThreadCalls = false;
            txtIP.Text = "0.0.0.0";
            txtPort.Text = "2025";
            
            // 初始化模拟数据
            mockData[1] = new MockRollerData { Barcode = "BC001", LockStatus = 0, HasPallet = 1, Weight = 150, ErrorCode = 0x00, CargoBarcode = "PAL25102400001" };
            mockData[2] = new MockRollerData { Barcode = "BC002", LockStatus = 1, HasPallet = 1, Weight = 200, ErrorCode = 0x00, CargoBarcode = "PAL25102400002" };
            mockData[3] = new MockRollerData { Barcode = "", LockStatus = 0, HasPallet = 0, Weight = 0, ErrorCode = 0x01, CargoBarcode = "" };
            
            txtMsg.AppendText("模拟PLC服务器已初始化，包含3个滚筒段的测试数据（新协议 36字节）\r\n");
        }

        private void btnGetLocalIP_Click(object sender, EventArgs e)
        {
            foreach (IPAddress IP in System.Net.Dns.GetHostAddresses(Dns.GetHostName()))
            {
                if (IP.AddressFamily == AddressFamily.InterNetwork)
                {
                    txtIP.Text = IP.ToString();
                    break;
                }
            }
        }

        private void btnServerConn_Click(object sender, EventArgs e)
        {
            try
            {
                if (socketWatch != null && socketWatch.IsBound)
                {
                    StopService();
                    return;
                }

                socketWatch = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                IPAddress ipaddress = IPAddress.Parse(txtIP.Text.Trim());
                IPEndPoint endpoint = new IPEndPoint(ipaddress, int.Parse(txtPort.Text.Trim()));
                socketWatch.Bind(endpoint);
                socketWatch.Listen(20);
                
                threadWatch = new Thread(WatchConnecting) { IsBackground = true };
                threadWatch.Start();
                
                txtMsg.AppendText($"开始监听客户端连接... {endpoint}\r\n");
                btnServerConn.Text = "停止服务";
            }
            catch (Exception ex)
            {
                txtMsg.AppendText($"服务启动失败: {ex.Message}\r\n");
            }
        }

        private void StopService()
        {
            try
            {
                if (socketWatch != null) socketWatch.Close();
                if (socConnection != null) socConnection.Close();
                txtMsg.AppendText("服务已停止\r\n");
                btnServerConn.Text = "启动服务";
            }
            catch { }
        }

        private void WatchConnecting()
        {
            while (true)
            {
                try
                {
                    socConnection = socketWatch.Accept();
                    txtMsg.AppendText("客户端连接成功!\r\n");
                    new Thread(new ParameterizedThreadStart(ProcessClientMessage)) { IsBackground = true }.Start(socConnection);
                }
                catch { break; }
            }
        }

        private void ProcessClientMessage(object socketClientPara)
        {
            Socket socketServer = socketClientPara as Socket;
            byte[] receiveBuffer = new byte[1024];

            while (true)
            {
                try
                {
                    int length = socketServer.Receive(receiveBuffer);
                    if (length > 0)
                    {
                        txtMsg.AppendText($"[{DateTime.Now:HH:mm:ss.fff}] [接收] 收到 {length} 字节数据\r\n");
                        string hexData = BitConverter.ToString(receiveBuffer, 0, length).Replace("-", " ");
                        txtMsg.AppendText($"[接收] 原始数据: {hexData}\r\n");

                        byte[] responseData = ParseAndGenerateResponse(receiveBuffer, length);
                        if (responseData != null && responseData.Length > 0)
                        {
                            socketServer.Send(responseData);
                            txtMsg.AppendText($"[发送] 已发送 {responseData.Length} 字节响应数据\r\n");
                        }
                    }
                }
                catch (Exception ex)
                {
                    txtMsg.AppendText($"客户端已断开: {ex.Message}\r\n");
                    break;
                }
            }
        }

        private byte[] ParseAndGenerateResponse(byte[] buffer, int length)
        {
            try
            {
                if (length < 12) { txtMsg.AppendText("[错误] 命令报文不完整\r\n"); return null; }

                // 开始符 (2字节) - 大端序
                ushort startChar = ByteOrderHelper.ToUInt16BigEndian(buffer, 0);
                if (startChar != PlcProtocolConstants.START_CHAR) { txtMsg.AppendText($"[错误] 开始符不正确\r\n"); return null; }

                byte senderId = buffer[2];
                byte receiverId = buffer[3];
                byte commandCode = buffer[4];
                // 参数1 (2字节) - 大端序
                ushort param1 = ByteOrderHelper.ToUInt16BigEndian(buffer, 5);
                // 参数2 (2字节) - 大端序
                ushort param2 = ByteOrderHelper.ToUInt16BigEndian(buffer, 7);

                txtMsg.AppendText($"========================================\r\n");
                txtMsg.AppendText($"[解析] 发送方: {senderId:X2}, 接收方: {receiverId:X2}\r\n");
                txtMsg.AppendText($"[解析] 命令码: {commandCode:X2}, 参数1: {param1}, 参数2: {param2}\r\n");

                PlcResponse response = GenerateMockResponse(commandCode, param1, param2);
                if (response != null)
                {
                    txtMsg.AppendText($"[响应] {response}\r\n");
                    txtMsg.AppendText($"========================================\r\n");
                    return SerializeResponse(response);
                }
                return null;
            }
            catch (Exception ex)
            {
                txtMsg.AppendText($"[错误] 解析失败: {ex.Message}\r\n");
                return null;
            }
        }

        private PlcResponse GenerateMockResponse(byte commandCode, ushort param1, ushort param2)
        {
            PlcResponse response = new PlcResponse();
            response.StartChar = PlcProtocolConstants.START_CHAR;
            response.SenderId = PlcProtocolConstants.SENDER_PLC;
            response.ReceiverId = PlcProtocolConstants.RECEIVER_RCS;
            response.CommandCode = commandCode;

            switch (commandCode)
            {
                case PlcProtocolConstants.CMD_QUERY_ROLLER_SEGMENT: // 查询
                    response.RollerSegmentNo = param1;
                    if (mockData.ContainsKey(param1))
                    {
                        var data = mockData[param1];
                        response.Barcode = Encoding.ASCII.GetBytes(data.Barcode.PadRight(7, '\0'));
                        response.LockStatus = data.LockStatus;
                        response.HasPallet = data.HasPallet;
                        response.Weight = data.Weight;
                        response.ErrorCode = data.ErrorCode;
                        response.CargoBarcode = data.CargoBarcode;
                    }
                    else
                    {
                        response.Barcode = new byte[7];
                        response.ErrorCode = PlcProtocolConstants.ERROR_NO_BARCODE;
                        response.CargoBarcode = "";
                    }
                    break;

                case PlcProtocolConstants.CMD_LOCK_ROLLER_SEGMENT: // 锁定
                    response.RollerSegmentNo = param1;
                    response.Barcode = new byte[7];
                    response.LockStatus = (byte)param2;
                    response.HasPallet = 1;
                    response.Weight = 0;
                    response.ErrorCode = PlcProtocolConstants.ERROR_OK;
                    response.CargoBarcode = "";
                    if (mockData.ContainsKey(param1))
                        mockData[param1].LockStatus = (byte)param2;
                    break;

                case PlcProtocolConstants.CMD_SET_DESTINATION_ROLLER_SEGMENT: // 设置
                    response.RollerSegmentNo = param1;
                    response.Barcode = new byte[7];
                    response.LockStatus = 0;
                    response.HasPallet = 1;
                    response.Weight = 0;
                    response.ErrorCode = PlcProtocolConstants.ERROR_OK;
                    response.CargoBarcode = "";
                    break;
            }

            response.Reserved1 = 0;
            response.Reserved2 = 0;
            return response;
        }

        private byte[] SerializeResponse(PlcResponse response)
        {
            try
            {
                byte[] buffer = new byte[36];  // 硬编码 36 字节
                int offset = 0;
                
                // 开始符 (2字节) - 大端序
                ByteOrderHelper.ToBigEndianBytes(response.StartChar).CopyTo(buffer, offset); 
                offset += 2;
                
                // 发送方 (1字节)
                buffer[offset++] = response.SenderId;
                
                // 接收方 (1字节)
                buffer[offset++] = response.ReceiverId;
                
                // 命令码 (1字节)
                buffer[offset++] = response.CommandCode;
                
                // 滚筒段号 (2字节) - 大端序
                ByteOrderHelper.ToBigEndianBytes(response.RollerSegmentNo).CopyTo(buffer, offset); 
                offset += 2;
                
                // 条码号 (7字节)
                if (response.Barcode == null || response.Barcode.Length != 7)
                {
                    txtMsg.AppendText($"[警告] Barcode 长度不正确: {response.Barcode?.Length ?? 0}\r\n");
                    response.Barcode = new byte[7];
                }
                Array.Copy(response.Barcode, 0, buffer, offset, 7); 
                offset += 7;
                
                // 锁定状态 (1字节)
                buffer[offset++] = response.LockStatus;
                
                // 是否有栈板 (1字节)
                buffer[offset++] = response.HasPallet;
                
                // 重量 (2字节) - 大端序
                ByteOrderHelper.ToBigEndianBytes(response.Weight).CopyTo(buffer, offset); 
                offset += 2;
                
                // 错误码 (1字节) - 位标志
                buffer[offset++] = response.ErrorCode;
                
                // 货物条码号 (14字节) - 使用固定的模拟数据
                string cargoBarcode = "PAL25102400013";  // 固定模拟数据
                byte[] cargoBytes = Encoding.ASCII.GetBytes(cargoBarcode);
                if (cargoBytes.Length > 14)
                {
                    Array.Copy(cargoBytes, 0, buffer, offset, 14);
                }
                else
                {
                    Array.Copy(cargoBytes, 0, buffer, offset, cargoBytes.Length);
                    // 填充剩余的字节为 0
                    for (int i = cargoBytes.Length; i < 14; i++)
                    {
                        buffer[offset + i] = 0;
                    }
                }
                offset += 14;
                
                // 保留1 (1字节)
                buffer[offset++] = response.Reserved1;
                
                // 保留2 (2字节) - 大端序
                byte[] reserved2Bytes = ByteOrderHelper.ToBigEndianBytes(response.Reserved2);
                Array.Copy(reserved2Bytes, 0, buffer, offset, 2);
                
                return buffer;
            }
            catch (Exception ex)
            {
                txtMsg.AppendText($"[错误] SerializeResponse 失败: {ex.Message}\r\n");
                throw;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopService();
            base.OnFormClosing(e);
        }
    }

    public class MockRollerData
    {
        public string Barcode { get; set; }
        public byte LockStatus { get; set; }
        public byte HasPallet { get; set; }
        public ushort Weight { get; set; }
        public byte ErrorCode { get; set; }
        public string CargoBarcode { get; set; }
    }
}