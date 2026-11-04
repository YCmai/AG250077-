using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Domain.Services;
using Volo.Abp.Uow;
using WMS.StorageModule.Domain.Shared;
using WMS.StorageModule.Domain;
using Volo.Abp.DependencyInjection;
using Volo.Abp;
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.EntityFrameworkCore.Metadata;
using Spark.Application;

namespace Spark.Service
{

    /// <summary>
    /// 实现对LineCallInputOrder的启动移储。
    /// </summary>
    public class DbManager : DomainService
    {
        private readonly string _connectionString;

        // 默认构造函数
        public DbManager()
        {
            _connectionString = "Server=.;Database=NDC8;User Id=sa;Password=Sg123456;";
        }

        public async Task<IEnumerable<EventLog>> GetAllAsync()
        {
            using (var connection = new SqlConnection(_connectionString))
            {
                await connection.OpenAsync();
                var sql = "SELECT * FROM EventLog";
                return await connection.QueryAsync<EventLog>(sql);
            }
        }
    }

}
