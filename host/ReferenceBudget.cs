using System;
namespace PSAICanvas {
// User references and the range guide are mandatory. Optional internal context
// must fit the remaining capacity without renumbering the user's references.
public static class ReferenceBudget {
    public static bool[] Contexts(int userCount,int? maximum,int mandatoryExtras,bool scene,bool detail) {
        if(userCount<0 || mandatoryExtras<0)throw new ArgumentOutOfRangeException();
        int required=1+userCount+mandatoryExtras;
        if(maximum.HasValue && required>maximum.Value)throw new Exception("此模型最多接受 "+maximum.Value+" 张图片；本次主图、用户参考和必要范围图共 "+required+" 张。请减少参考图或换模型；尚未提交生成。");
        int room=maximum.HasValue?maximum.Value-required:2;
        bool useScene=scene&&room>0;if(useScene)room--;
        return new[]{useScene,detail&&room>0};
    }
}
}
