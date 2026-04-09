using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using Volo.Abp.Domain.Entities;

namespace AciModule.Domain.Entitys
{
    public class CoupEventLog : Entity
    {
        public int Id { get; set; }
       
        public int EventCode { get; set; }

        public int Parameter1 { get; set; }
       
        public int Parameter2 { get; set; }
      
        public int Parameter3 { get; set; }
       
        public string? EventString { get; set; }

        public DateTime EventTime { get; set; }

        public bool Excute { get; set; }

        public DateTime? ExcuteTime { get; set; }

        public int Count { get; set; }

        public override object[] GetKeys()
        {
            return new object[] { Id };
        }

    }
}
