using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.SqlClient;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using Dapper;



namespace Service
{
    public class DbService
    {

        string connectionString = ConfigurationManager.ConnectionStrings["conn"].ToString();


        public UserTask UserTaskQuery(UserTask model)
        {
            try
            {
                using (IDbConnection connection = new SqlConnection(connectionString))
                {
                    return connection.Query<UserTask>("select * from UserTask where PlaceCode3=@PlaceCode3 and (TaskStatus = 1 or TaskStatus =2) ", model).FirstOrDefault();
                }
            }
            catch (Exception)
            {

                throw;
            }

        }


        public UserTask UserTaskQueryPlace1(UserTask model)
        {
            try
            {
                using (IDbConnection connection = new SqlConnection(connectionString))
                {
                    return connection.Query<UserTask>("select * from UserTask where PlaceCode1=@PlaceCode1 and  (TaskStatus = 1 or TaskStatus =2)", model).FirstOrDefault();
                }
            }
            catch (Exception)
            {

                throw;
            }

        }

        //public AandMovementStationSetting GetAandMovementStationSettingBySort(AandMovementStationSetting model)
        //{
        //    try
        //    {
        //        using (IDbConnection connection = new SqlConnection(connectionString))
        //        {
        //            return connection.Query<AandMovementStationSetting>("select * from AandMovementStationSettings where Sort=@Sort", model).FirstOrDefault();
        //        }
        //    }
        //    catch (Exception)
        //    {

        //        throw;
        //    }

        //}


        public AutoStationSetting GetAutoStationSettingBySort(AutoStationSetting model)
        {
            try
            {
                using (IDbConnection connection = new SqlConnection(connectionString))
                {
                    return connection.Query<AutoStationSetting>("select * from AutoStationSettings where Sort=@Sort", model).FirstOrDefault();
                }
            }
            catch (Exception)
            {

                throw;
            }

        }

        public AutoStationSetting GetAutoStationSettingByNode(AutoStationSetting model)
        {
            try
            {
                using (IDbConnection connection = new SqlConnection(connectionString))
                {
                    return connection.Query<AutoStationSetting>("select * from AutoStationSettings where Node=@Node", model).FirstOrDefault();
                }
            }
            catch (Exception)
            {

                throw;
            }

        }


        //public int UpdateAandMovementStationSetting(AandMovementStationSetting model)
        //{
        //    try
        //    {
        //        using (IDbConnection connection = new SqlConnection(connectionString))
        //        {
        //            return connection.Execute("update AandMovementStationSettings set SignalStatus = 1 where  Sort =@Sort", model);
        //        }
        //    }
        //    catch (Exception)
        //    {

        //        throw;
        //    }
        //}

        public int UpdateAutoStationSetting(AutoStationSetting model)
        {
            try
            {
                using (IDbConnection connection = new SqlConnection(connectionString))
                {
                    return connection.Execute("update AutoStationSettings set SignalStatus = @SignalStatus where  Sort =@Sort", model);
                }
            }
            catch (Exception)
            {

                throw;
            }
        }


        public int UpdateAutoStationSettingByNode(AutoStationSetting model)
        {
            try
            {
                using (IDbConnection connection = new SqlConnection(connectionString))
                {
                    return connection.Execute("update AutoStationSettings set SignalStatus = @SignalStatus where  Node =@Node", model);
                }
            }
            catch (Exception)
            {

                throw;
            }
        }

        /// <summary>
        /// 插入
        /// </summary>
        /// <returns></returns>
        public int Insert(UserTask model)
        {
            try
            {
                using (IDbConnection connection = new SqlConnection(connectionString))
                {
                    return connection.Execute("insert into UserTask(DeviceId,DemandCode,TaskId,TaskStatus,Executed,CreatDateTime,OrderCode,PlaceCode1,PlaceCode2,PlaceCode3,OrderType) values(@DeviceId,@DemandCode,@TaskId,@TaskStatus,@Executed,@CreatDateTime,@OrderCode,@PlaceCode1,@PlaceCode2,@PlaceCode3,@OrderType)", model);
                }
            }
            catch (Exception)
            {

                throw;
            }
        }

        public int AandMovementMarkLogsInsert(AandMovementMarkLogs model)
        {
            try
            {
                using (IDbConnection connection = new SqlConnection(connectionString))
                {
                    return connection.Execute("insert into AandMovementMarkLogs(Content,CreateDateTime) values(@Content,@CreateDateTime)", model);
                }
            }
            catch (Exception)
            {

                throw;
            }
        }


    }
}
