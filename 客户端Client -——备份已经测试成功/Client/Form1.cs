using System;
using System.Collections.Generic;
using System.Configuration;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Service
{
    /// <summary>
    /// RCS客户端主窗体
    /// 功能：与PLC进行TCP/IP Socket通信，支持查询、锁定和设置滚筒段
    /// </summary>
    public partial class Form1 : Form
    {
        #region 私有字段

        /// <summary>
        /// 客户端Socket对象
        /// </summary>
        private Socket socketClient = null;

        /// <summary>
        /// 接收消息的后台线程
        /// </summary>
        private Thread threadClient = null;

        /// <summary>
        /// 是否已连接到PLC
        /// </summary>
        private bool isConnected = false;

        /// <summary>
        /// 接收缓冲区
        /// </summary>
        private byte[] receiveBuffer = new byte[1024];

        /// <summary>
        /// 数据库助手
        /// </summary>
        private DatabaseHelper databaseHelper = null;

        /// <summary>
        /// PLC命令处理服务
        /// </summary>
        private PlcCommandService commandService = null;

        /// <summary>
        /// 数据库连接字符串（从App.config读取）
        /// </summary>
        private string CONNECTION_STRING
        {
            get
            {
                try
                {
                    // 从App.config读取连接字符串
                    return ConfigurationManager.ConnectionStrings["PlcDbConnection"]?.ConnectionString
                        ?? "Server=localhost;Database=PlcDB;Integrated Security=true;Connection Timeout=5;";
                }
                catch
                {
                    // 如果读取失败，使用默认连接字符串
                    return "Server=localhost;Database=PlcDB;Integrated Security=true;Connection Timeout=5;";
                }
            }
        }

        #endregion

        #region 构造函数

        /// <summary>
        /// 构造函数
        /// </summary>
        public Form1()
        {
            InitializeComponent();
            
            // 关闭对文本框的非法线程操作检查（允许跨线程访问UI控件）
            TextBox.CheckForIllegalCrossThreadCalls = false;
            
            // 初始化UI状态
            InitializeUI();
            
            // ========== 单机测试模式：暂时屏蔽数据库功能 ==========
            // 初始化数据库助手
            //try
            //{
            //    databaseHelper = new DatabaseHelper(CONNECTION_STRING);
            //    AppendLog("数据库助手初始化成功");
            //}
            //catch (Exception ex)
            //{
            //    AppendLog($"数据库助手初始化失败: {ex.Message}");
            //}
            
            // 添加日志
            //AppendLog("程序已启动（单机测试模式，数据库功能已屏蔽），等待连接PLC...");
            AppendLog("程序已启动，等待连接PLC...");
        }

        /// <summary>
        /// 初始化UI控件状态
        /// </summary>
        private void InitializeUI()
        {
            // 设置默认IP和端口（根据协议要求，端口应为2025）
            txtIP.Text = "127.0.0.1"; // 默认IP地址，使用本地回环地址进行测试
            txtPort.Text = "2025"; // PLC固定监听端口
            
            // 禁用发送按钮（未连接时不可用）
            btnSendMsg.Enabled = false;
            
            // 设置发送文本框的提示文本（可选）
            txtClientSendMsg.Text = "输入命令参数";
        }

        #endregion

        #region 连接/断开连接

        /// <summary>
        /// 连接服务端按钮点击事件
        /// 功能：连接到PLC服务器
        /// </summary>
        private void btnServerConn_Click(object sender, EventArgs e)
        {
            try
            {
                // 如果已连接，则先断开连接
                if (isConnected)
                {
                    DisconnectFromPLC();
                    return;
                }

                // 验证IP地址和端口
                if (string.IsNullOrWhiteSpace(txtIP.Text))
                {
                    MessageBox.Show("请输入PLC的IP地址！", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                if (string.IsNullOrWhiteSpace(txtPort.Text))
                {
                    MessageBox.Show("请输入PLC的端口号！", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                // 解析IP地址
                IPAddress ipAddress;
                if (!IPAddress.TryParse(txtIP.Text.Trim(), out ipAddress))
                {
                    MessageBox.Show("IP地址格式不正确！", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                // 解析端口号
                int port;
                if (!int.TryParse(txtPort.Text.Trim(), out port) || port <= 0 || port > 65535)
                {
                    MessageBox.Show("端口号必须在1-65535之间！", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                // 创建Socket对象
                socketClient = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                
                // 创建远程节点
                IPEndPoint endpoint = new IPEndPoint(ipAddress, port);
                
                AppendLog($"正在连接PLC服务器 {ipAddress}:{port}...");
                
                // 同步连接（可以设置超时时间）
                IAsyncResult result = socketClient.BeginConnect(endpoint, null, null);
                bool success = result.AsyncWaitHandle.WaitOne(5000, true); // 5秒超时
                
                if (!success)
                {
                    socketClient.Close();
                    AppendLog("连接超时，请检查网络和PLC地址！");
                    return;
                }
                
                socketClient.EndConnect(result);
                
                // 连接成功，更新状态
                isConnected = true;
                AppendLog($"成功连接到PLC服务器 {ipAddress}:{port}");
                AppendLog("准备接收PLC响应数据...");
                
                // 更新UI状态
                btnListenServer.Text = "断开连接";
                btnSendMsg.Enabled = true;
                txtIP.Enabled = false;
                txtPort.Enabled = false;
                
                // 启动接收线程
                threadClient = new Thread(ReceiveMessageFromPLC);
                threadClient.IsBackground = true; // 设置为后台线程，程序退出时自动结束
                threadClient.Start();
                
                AppendLog("接收线程已启动");
                
                // ========== 单机测试模式：暂时屏蔽命令处理服务 ==========
                // 启动命令处理服务
                //if (databaseHelper != null)
                //{
                //    commandService = new PlcCommandService(databaseHelper, socketClient);
                //    commandService.OnLogMessage += AppendLog;
                //    commandService.Start();
                //}
                //AppendLog("注意：命令处理服务已禁用（单机测试模式）");
            }
            catch (SocketException ex)
            {
                AppendLog($"连接失败：{ex.Message}");
                MessageBox.Show($"连接失败：{ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                DisconnectFromPLC();
            }
            catch (Exception ex)
            {
                AppendLog($"发生异常：{ex.Message}");
                MessageBox.Show($"发生异常：{ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                DisconnectFromPLC();
            }
        }

        /// <summary>
        /// 断开与PLC的连接
        /// </summary>
        private void DisconnectFromPLC()
        {
            try
            {
                isConnected = false;
                
                // 停止命令处理服务
                if (commandService != null)
                {
                    commandService.Stop();
                    commandService.OnLogMessage -= AppendLog;
                    commandService = null;
                }
                
                // 关闭Socket连接
                if (socketClient != null && socketClient.Connected)
                {
                    socketClient.Close();
                    socketClient = null;
                }
                
                // 停止接收线程
                if (threadClient != null && threadClient.IsAlive)
                {
                    threadClient.Abort();
                    threadClient = null;
                }
                
                // 更新UI状态
                btnListenServer.Text = "连接服务端";
                btnSendMsg.Enabled = false;
                txtIP.Enabled = true;
                txtPort.Enabled = true;
                
                AppendLog("已断开与PLC的连接");
            }
            catch (Exception ex)
            {
                AppendLog($"断开连接时发生异常：{ex.Message}");
            }
        }

        #endregion

        #region 接收数据

        /// <summary>
        /// 接收PLC发来的消息（在后台线程中运行）
        /// </summary>
        private void ReceiveMessageFromPLC()
        {
            while (isConnected && socketClient != null && socketClient.Connected)
            {
                try
                {
                    // 接收数据
                    int bytesReceived = socketClient.Receive(receiveBuffer);
                    
                    if (bytesReceived > 0)
                    {
                        // 复制接收到的数据到一个新数组
                        byte[] receivedData = new byte[bytesReceived];
                        Array.Copy(receiveBuffer, 0, receivedData, 0, bytesReceived);
                        
                        AppendLog($"[接收] 收到 {bytesReceived} 字节数据");
                        
                        // 显示原始16进制数据（每个字节单独显示，便于调试）
                        string hexData = BitConverter.ToString(receivedData, 0, bytesReceived).Replace("-", " ");
                        AppendLog($"[接收] 原始数据 (HEX): {hexData}");
                        
                        // 显示每个字节的详细信息
                        AppendLog($"[接收] 详细字节信息:");
                        for (int i = 0; i < Math.Min(bytesReceived, 50); i++) // 最多显示前50个字节
                        {
                            AppendLog($"  字节[{i:00}]: 0x{receivedData[i]:X2} ({receivedData[i]})");
                        }
                        
                        // 尝试解析PLC响应
                        PlcResponse response;
                        if (MessageParser.TryParsePlcResponse(receivedData, bytesReceived, out response))
                        {
                            HandlePlcResponse(response);
                        }
                        else
                        {
                            AppendLog("[接收] 数据解析失败：未找到完整报文或格式不正确");
                        }
                        
                        // 清空缓冲区（可选，如果需要处理粘包问题）
                        Array.Clear(receiveBuffer, 0, receiveBuffer.Length);
                    }
                    else
                    {
                        // 连接已关闭
                        AppendLog("[接收] PLC主动断开连接");
                        DisconnectFromPLC();
                        break;
                    }
                }
                catch (SocketException ex)
                {
                    if (isConnected)
                    {
                        AppendLog($"[接收] Socket异常：{ex.Message}");
                        DisconnectFromPLC();
                    }
                    break;
                }
                catch (ThreadAbortException)
                {
                    // 线程被终止
                    break;
                }
                catch (Exception ex)
                {
                    AppendLog($"[接收] 发生异常：{ex.Message}");
                }
            }
        }

        /// <summary>
        /// 处理PLC响应数据
        /// </summary>
        /// <param name="response">PLC响应对象</param>
        private void HandlePlcResponse(PlcResponse response)
        {
            AppendLog("=========================================");
            AppendLog("[响应] " + response.ToString());
            AppendLog("=========================================");
            
            // 根据命令码显示详细信息
            switch (response.CommandCode)
            {
                case PlcProtocolConstants.CMD_QUERY_ROLLER_SEGMENT:
                    AppendLog($"[查询响应] 滚筒段号: {response.RollerSegmentNo}");
                    AppendLog($"[查询响应] 条码: {response.GetBarcodeString()}");
                    AppendLog($"[查询响应] 锁定状态: {response.GetLockStatusString()}");
                    AppendLog($"[查询响应] 栈板状态: {response.GetHasPalletString()}");
                    AppendLog($"[查询响应] 重量: {response.Weight} kg");
                    AppendLog($"[查询响应] 执行结果: {response.GetErrorMessage()}");
                    break;
                    
                case PlcProtocolConstants.CMD_LOCK_ROLLER_SEGMENT:
                    AppendLog($"[锁定响应] 滚筒段号: {response.RollerSegmentNo}");
                    AppendLog($"[锁定响应] 锁定状态: {response.GetLockStatusString()}");
                    AppendLog($"[锁定响应] 执行结果: {response.GetErrorMessage()}");
                    break;
                    
                case PlcProtocolConstants.CMD_SET_DESTINATION_ROLLER_SEGMENT:
                    AppendLog($"[设置响应] 滚筒段号: {response.RollerSegmentNo}");
                    AppendLog($"[设置响应] 执行结果: {response.GetErrorMessage()}");
                    break;
                    
                default:
                    AppendLog($"[响应] 未知命令码: {response.CommandCode:X2}");
                    break;
            }
            
            // 检查是否执行成功
            if (response.IsSuccess())
            {
                AppendLog("[响应] ✓ 操作成功");
            }
            else
            {
                AppendLog($"[响应] ✗ 操作失败: {response.GetErrorMessage()}");
            }
            
            // ========== 单机测试模式：暂时屏蔽命令服务处理 ==========
            // 如果有命令服务，让其处理响应
            //if (commandService != null)
            //{
            //    commandService.HandlePlcResponse(response);
            //}
        }

        #endregion

        #region 发送数据

        /// <summary>
        /// 发送消息按钮点击事件
        /// 功能：根据输入的命令发送相应的PLC命令
        /// </summary>
        private void btnSendMsg_Click(object sender, EventArgs e)
        {
            try
            {
                // 检查是否已连接
                if (!isConnected || socketClient == null || !socketClient.Connected)
                {
                    MessageBox.Show("未连接到PLC服务器！", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                
                // 获取输入的命令（假设用户输入的是命令代码和参数，用空格分隔）
                // 例如：03 1（查询段号1）、05 1 1（锁定段号1）、07 1 2（设置段号1的目的为2）
                string inputText = txtClientSendMsg.Text.Trim();
                
                // 显示用户输入的命令到聊天框
                AppendLog($"用户输入的命令: {inputText}");
                
                if (string.IsNullOrWhiteSpace(inputText))
                {
                    MessageBox.Show("请输入命令参数！\n\n格式说明：\n" +
                                    "查询: 03 段号\n" +
                                    "锁定: 05 段号 1(锁定)/0(解锁)\n" +
                                    "设置: 07 当前段号 目标段号", 
                                    "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                
                // 解析命令
                string[] parts = inputText.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    MessageBox.Show("命令参数不足！", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                
                // 解析命令码
                byte commandCode;
                if (!byte.TryParse(parts[0], System.Globalization.NumberStyles.HexNumber, null, out commandCode))
                {
                    MessageBox.Show("命令码格式错误！", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                
                // 根据命令码创建相应的命令对象
                RcsCommandBase command = null;
                
                switch (commandCode)
                {
                    case PlcProtocolConstants.CMD_QUERY_ROLLER_SEGMENT:
                        // 查询命令：03 段号
                        if (parts.Length >= 2)
                        {
                            ushort segmentNo = ushort.Parse(parts[1]);
                            command = new RcsQueryRollerSegmentCommand(segmentNo);
                        }
                        break;
                        
                    case PlcProtocolConstants.CMD_LOCK_ROLLER_SEGMENT:
                        // 锁定命令：05 段号 0/1
                        if (parts.Length >= 3)
                        {
                            ushort segmentNo = ushort.Parse(parts[1]);
                            bool isLocked = int.Parse(parts[2]) != 0;
                            command = new RcsLockRollerSegmentCommand(segmentNo, isLocked);
                        }
                        break;
                        
                    case PlcProtocolConstants.CMD_SET_DESTINATION_ROLLER_SEGMENT:
                        // 设置目的段命令：07 当前段号 目标段号
                        if (parts.Length >= 3)
                        {
                            ushort currentSegmentNo = ushort.Parse(parts[1]);
                            ushort destinationSegmentNo = ushort.Parse(parts[2]);
                            command = new RcsSetDestinationRollerSegmentCommand(currentSegmentNo, destinationSegmentNo);
                        }
                        break;
                        
                    default:
                        MessageBox.Show("未知的命令码！", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                }
                
                if (command != null)
                {
                    // 发送命令
                    SendCommandToPLC(command);
                    txtClientSendMsg.Clear(); // 清空输入框
                }
            }
            catch (Exception ex)
            {
                AppendLog($"[发送] 发生异常：{ex.Message}");
                MessageBox.Show($"发送失败：{ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// 发送命令到PLC
        /// </summary>
        /// <param name="command">命令对象</param>
        private void SendCommandToPLC(RcsCommandBase command)
        {
            try
            {
                // 将命令对象转换为字节数组
                byte[] commandBytes = command.ToBytes();
                
                AppendLog("=========================================");
                AppendLog($"[发送] {command.ToString()}");
                AppendLog($"[发送] 准备发送 {commandBytes.Length} 字节数据");
                
                // 显示原始16进制数据
                string hexData = BitConverter.ToString(commandBytes).Replace("-", " ");
                AppendLog($"[发送] 原始数据 (HEX): {hexData}");
                
                // 显示每个字节的详细信息
                AppendLog($"[发送] 详细字节信息:");
                for (int i = 0; i < commandBytes.Length; i++)
                {
                    AppendLog($"  字节[{i:00}]: 0x{commandBytes[i]:X2} ({commandBytes[i]})");
                }
                
                // 发送数据
                int bytesSent = socketClient.Send(commandBytes);
                AppendLog($"[发送] ✓ 实际已发送 {bytesSent} 字节数据");
                AppendLog("=========================================");
            }
            catch (SocketException ex)
            {
                AppendLog($"[发送] Socket异常：{ex.Message}");
                MessageBox.Show($"发送失败：{ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                DisconnectFromPLC();
            }
            catch (Exception ex)
            {
                AppendLog($"[发送] 发生异常：{ex.Message}");
                MessageBox.Show($"发送失败：{ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// 文本框回车键发送事件
        /// </summary>
        private void txtClientSendMsg_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && btnSendMsg.Enabled)
            {
                btnSendMsg_Click(sender, e);
            }
        }

        #endregion

        #region 辅助方法

        /// <summary>
        /// 添加日志到文本框
        /// </summary>
        /// <param name="message">日志消息</param>
        private void AppendLog(string message)
        {
            try
            {
                string logEntry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}";
                txtMsg.AppendText(logEntry + Environment.NewLine);
                
                // 自动滚动到底部
                txtMsg.SelectionStart = txtMsg.Text.Length;
                txtMsg.ScrollToCaret();
            }
            catch (Exception ex)
            {
                // 忽略日志记录异常
            }
        }

        #endregion

        #region 窗口关闭事件

        /// <summary>
        /// 窗体关闭事件
        /// </summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 断开连接
            DisconnectFromPLC();
            
            base.OnFormClosing(e);
        }

        #endregion
    }
}
