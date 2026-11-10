import os
import time
import logging
import traceback
from typing import Dict, Any

try:
    from ai.engine.analyze import analyze as run_raw_analysis
except ImportError:
    from analyze import analyze as run_raw_analysis

logger = logging.getLogger("WaveEyeAdapter")

class AnalysisAdapter:
    @staticmethod
    def process_job(video_path: str, job_id: str, lease_heartbeat_callback=None) -> Dict[str, Any]:
        start_time = time.time()
        if not os.path.exists(video_path):
            return {
                "job_id": job_id,
                "status": "FAILED",
                "error_code": "ERR_FILE_NOT_FOUND",
                "segments": [],
                "processing_ms": 0,
                "message": f"Video file not found at {video_path}"
            }
        try:
            raw_result = run_raw_analysis(video_path, job_id=job_id)
            if raw_result.get("status") != "SUCCEEDED":
                return {
                    "job_id": job_id,
                    "status": "FAILED",
                    "error_code": raw_result.get("error_code", "ERR_ENGINE_FAILED"),
                    "segments": [],
                    "processing_ms": raw_result.get("processing_ms", int((time.time() - start_time) * 1000)),
                }
            
            summary_data = raw_result.get("summary", [])
            formatted_segments = [{
                "signal_type": item.get("signal_type"),
                "mean_value": item.get("mean_value"),
                "valid_count": item.get("valid_count"),
                "total_count": item.get("total_count")
            } for item in summary_data]

            return {
                "job_id": job_id,
                "status": "SUCCEEDED",
                "error_code": None,
                "segments": formatted_segments,
                "processing_ms": raw_result.get("processing_ms", int((time.time() - start_time) * 1000)),
            }
        except Exception as e:
            return {
                "job_id": job_id,
                "status": "FAILED",
                "error_code": "ERR_UNEXPECTED_EXCEPTION",
                "segments": [],
                "processing_ms": int((time.time() - start_time) * 1000),
                "message": str(e)
            }
