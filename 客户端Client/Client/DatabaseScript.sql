-- PLC命令队列表
CREATE TABLE PlcCommandQueue (
    Id BIGINT PRIMARY KEY IDENTITY(1,1),
    RollerLineNo TINYINT NOT NULL,           -- 滚筒线号 (1-255)
    RollerSegmentNo SMALLINT NOT NULL,       -- 滚筒段号
    CommandCode TINYINT NOT NULL,            -- 命令码
    Param1 SMALLINT NOT NULL DEFAULT 0,      -- 参数1
    Param2 TINYINT NOT NULL DEFAULT 0,       -- 参数2
    Status VARCHAR(50) NOT NULL DEFAULT 'Pending',  -- 状态: Pending, Sending, Sent, Completed, Failed
    ResponseData NVARCHAR(MAX),              -- 响应数据(JSON格式)
    ErrorMessage NVARCHAR(500),              -- 错误信息
    CreateTime DATETIME NOT NULL DEFAULT GETDATE(),
    UpdateTime DATETIME NOT NULL DEFAULT GETDATE(),
    CompleteTime DATETIME                    -- 完成时间
);

-- 创建索引以提高查询性能
CREATE INDEX IX_PlcCommandQueue_Status ON PlcCommandQueue(Status);
CREATE INDEX IX_PlcCommandQueue_CreateTime ON PlcCommandQueue(CreateTime);
CREATE INDEX IX_PlcCommandQueue_RollerLineNo ON PlcCommandQueue(RollerLineNo);

-- 滚筒线状态表
CREATE TABLE RollerStatus (
    RollerSegmentNo SMALLINT PRIMARY KEY,    -- 滚筒段号
    Barcode VARCHAR(20),                     -- 条码号
    LockStatus TINYINT NOT NULL DEFAULT 0,   -- 锁定状态: 0=解锁, 1=锁定
    HasPallet TINYINT NOT NULL DEFAULT 0,    -- 是否有栈板: 0=无, 1=有
    Weight SMALLINT NOT NULL DEFAULT 0,      -- 重量(单位: kg)
    ErrorCode TINYINT NOT NULL DEFAULT 0,    -- 错误码
    UpdateTime DATETIME NOT NULL DEFAULT GETDATE()  -- 更新时间
);

-- 创建索引
CREATE INDEX IX_RollerStatus_UpdateTime ON RollerStatus(UpdateTime);

-- 插入测试数据（可选）
INSERT INTO RollerStatus (RollerSegmentNo, Barcode, LockStatus, HasPallet, Weight, ErrorCode)
VALUES 
    (1, 'BC001', 0, 1, 150, 0),
    (2, 'BC002', 1, 1, 200, 0),
    (3, '', 0, 0, 0, 1);
