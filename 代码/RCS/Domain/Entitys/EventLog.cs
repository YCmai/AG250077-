using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Spark.Application
{
    public class EventLog
    {
        public int Counter { get; set; }


        public int EventType { get; set; }

        public int EventCode { get; set; }

        public int SourceType { get; set; }

        public int SourceID { get; set; }

        public int SourceIndex { get; set; }

        public int SourcePhysModule { get; set; }

        public int SourceSWModule { get; set; }
        public int Severity { get; set; }
        public DateTime EventTime { get; set; }
        public DateTime EventUTCTime { get; set; }
        public int NDC_Index { get; set; }
        public int Parameter1 { get; set; }
        public int Parameter1Type { get; set; }

        public int Parameter2 { get; set; }
        public int Parameter2Type { get; set; }
        public int Parameter3 { get; set; }
        public int Parameter3Type { get; set; }
        public int Parameter4 { get; set; }
        public int Parameter4Type { get; set; }
        public string EventString { get; set; }
       
    }
}
